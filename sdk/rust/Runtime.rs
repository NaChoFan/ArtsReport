// Windows 桌面运行时绑定。与 c/include/artsreport_runtime.h v1 的 UTF-8 cdecl 接口一致。
// 集成项目只需要 libloading 0.8；保留已加载模块到进程退出，避免卸载 Native AOT。
use libloading::os::windows::{
    Library, LOAD_LIBRARY_SEARCH_DEFAULT_DIRS, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR,
};
use std::{
    ffi::{c_char, c_int, c_void, CStr, CString},
    mem::ManuallyDrop,
    path::Path,
};

pub const AOT: i32 = 1;
pub const JIT: i32 = 2;
pub const SCRIPTS: i32 = 4;
pub const DESKTOP: i32 = 8;
pub const PREVIEW: i32 = 1;
pub const DESIGN: i32 = 2;
pub const DESIGN_SAMPLE: i32 = 1;

type Capabilities = unsafe extern "system" fn() -> c_int;
type Dialog =
    unsafe extern "system" fn(*mut c_void, c_int, *const c_char, *const c_char, c_int) -> c_int;
type Execute = unsafe extern "system" fn(*const c_char, *mut c_char, c_int) -> c_int;
type LastError = unsafe extern "system" fn(*mut c_char, c_int) -> c_int;

/// 一个已绑定的发布目录。只从指定目录加载库，缺少必需符号立即返回错误。
pub struct Runtime {
    module: ManuallyDrop<Library>,
    capabilities: Capabilities,
    dialog: Dialog,
    execute: Execute,
    error: LastError,
}

impl Runtime {
    /// 选择当前可执行文件同目录的运行时，避免在一次会话内混合使用多种发布。
    pub fn current() -> Result<Option<&'static Self>, String> {
        static CURRENT: std::sync::OnceLock<Result<Option<Runtime>, String>> =
            std::sync::OnceLock::new();
        CURRENT
            .get_or_init(|| {
                let exe = std::env::current_exe().map_err(|e| e.to_string())?;
                Self::load(exe.parent().ok_or("程序目录无效。")?)
            })
            .as_ref()
            .map(Option::as_ref)
            .map_err(Clone::clone)
    }

    /// 从调用方选定的可信目录加载。仅当文件不存在时返回空值供旧版部署兼容。
    pub fn load(directory: &Path) -> Result<Option<Self>, String> {
        let path = std::path::absolute(directory.join("ArtsReport.Runtime.dll"))
            .map_err(|e| e.to_string())?;
        if !path.try_exists().map_err(|e| e.to_string())? {
            return Ok(None);
        }
        // 加载的模块与进程同寿命，函数指针不会悬空。
        unsafe {
            let lib = ManuallyDrop::new(
                Library::load_with_flags(
                    &path,
                    LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS,
                )
                .map_err(|e| format!("无法加载 {}：{e}", path.display()))?,
            );
            Ok(Some(Self {
                capabilities: *lib
                    .get::<Capabilities>(b"ar_capabilities\0")
                    .map_err(|e| format!("缺少 ar_capabilities：{e}"))?,
                dialog: *lib
                    .get::<Dialog>(b"ar_dialog\0")
                    .map_err(|e| format!("缺少 ar_dialog：{e}"))?,
                execute: *lib
                    .get::<Execute>(b"ar_execute_script\0")
                    .map_err(|e| format!("缺少 ar_execute_script：{e}"))?,
                error: *lib
                    .get::<LastError>(b"ar_last_error\0")
                    .map_err(|e| format!("缺少 ar_last_error：{e}"))?,
                module: lib,
            }))
        }
    }

    /// 返回模式和可选组件的位集。发生错误时在同一线程立即取得诊断。
    pub fn capabilities(&self) -> Result<i32, String> {
        let flags = unsafe { (self.capabilities)() };
        if flags <= 0 {
            return Err(self.diagnostic(flags));
        }
        Ok(flags)
    }

    /// 显示产品模态窗口。只有设计时传入的样本可以进入设计器，不授予模板代码执行权限。
    ///
    /// # Safety
    /// owner 必须是当前线程持有的有效顶层窗口，直至同步调用返回。
    pub unsafe fn show_dialog(
        &self,
        owner: *mut c_void,
        mode: i32,
        template: &Path,
        items: Option<&str>,
    ) -> Result<(), String> {
        if self.capabilities()? & DESKTOP == 0 {
            return Err("当前发布未安装桌面窗口组件。".into());
        }
        let path = CString::new(template.to_str().ok_or("模板路径必须能转换为 UTF-8")?)
            .map_err(|_| "模板路径包含零字节。")?;
        let rows = items
            .map(CString::new)
            .transpose()
            .map_err(|_| "商品数据包含零字节。")?;
        let flags = if mode == DESIGN && rows.is_some() {
            DESIGN_SAMPLE
        } else {
            0
        };
        let status = unsafe {
            (self.dialog)(
                owner,
                mode,
                path.as_ptr(),
                rows.as_ref().map_or(std::ptr::null(), |x| x.as_ptr()),
                flags,
            )
        };
        if status != 0 {
            return Err(self.diagnostic(status));
        }
        Ok(())
    }

    /// 只执行已经审核的可信 C#。结果大于缓冲区时不自动重放脚本。
    pub fn execute_script(&self, trusted_source: &str) -> Result<String, String> {
        if self.capabilities()? & SCRIPTS == 0 {
            return Err("当前发布未安装脚本组件。".into());
        }
        let code = CString::new(trusted_source).map_err(|_| "脚本包含零字节。")?;
        let mut result = vec![0u8; 65536];
        let status = unsafe {
            (self.execute)(
                code.as_ptr(),
                result.as_mut_ptr().cast(),
                result.len() as c_int,
            )
        };
        if status != 0 {
            return Err(self.diagnostic(status));
        }
        CStr::from_bytes_until_nul(&result)
            .map_err(|_| "脚本结果没有结束符。".into())
            .and_then(|s| {
                s.to_str()
                    .map(str::to_owned)
                    .map_err(|e| format!("脚本结果不是 UTF-8：{e}"))
            })
    }

    /// 创建独占会话。先取得释放入口，确保所有错误路径均可释放。
    pub fn create(&self) -> Result<Report<'_>, String> {
        type Create = unsafe extern "system" fn(*mut isize) -> c_int;
        let mut handle = 0;
        unsafe {
            let destroy = self.symbol::<Destroy>(b"ar_destroy\0")?;
            let create = self.symbol::<Create>(b"ar_create\0")?;
            self.check(create(&mut handle))?;
            Ok(Report {
                runtime: self,
                handle,
                destroy,
            })
        }
    }

    /// 只从显式打印按钮进入。一次调用提交所有份数，不因错误自动重试。
    pub fn print(
        &self,
        template: &Path,
        rows: Option<&str>,
        queue: Option<&str>,
        copies: u16,
    ) -> Result<(), String> {
        let mut report = self.create()?;
        report.load(template)?;
        if let Some(rows) = rows {
            report.register_data("Items", rows)?;
        }
        report.print(queue, copies)?;
        report
            .close()
            .map_err(|_| "已提交打印，释放句柄失败，请勿重复提交。".into())
    }

    // 调用者按照 C 头文件匹配符号和签名。模块已固定至进程退出。
    unsafe fn symbol<T: Copy>(&self, name: &[u8]) -> Result<T, String> {
        unsafe { self.module.get::<T>(name) }
            .map(|symbol| *symbol)
            .map_err(|e| e.to_string())
    }

    fn check(&self, code: i32) -> Result<(), String> {
        if code == 0 {
            Ok(())
        } else {
            Err(self.diagnostic(code))
        }
    }

    fn diagnostic(&self, status: i32) -> String {
        let mut buffer = vec![0u8; 65536];
        let read = unsafe { (self.error)(buffer.as_mut_ptr().cast(), buffer.len() as c_int) };
        if read == 0 && buffer[0] != 0 {
            if let Ok(text) = CStr::from_bytes_until_nul(&buffer) {
                return text.to_string_lossy().into_owned();
            }
        }
        format!("报表运行时错误码 {status}")
    }
}

type Destroy = unsafe extern "system" fn(isize) -> c_int;
type Text = unsafe extern "system" fn(isize, *const c_char) -> c_int;
type Pair = unsafe extern "system" fn(isize, *const c_char, *const c_char) -> c_int;
type Target = unsafe extern "system" fn(isize, *const c_char, c_int) -> c_int;

fn utf8(value: &str) -> Result<CString, String> {
    CString::new(value).map_err(|_| "文本含有零字节。".into())
}

/// 独占报表句柄，离开作用域时自动释放。重新加载模板后需重新设置脚本信任范围。
pub struct Report<'a> {
    runtime: &'a Runtime,
    handle: isize,
    destroy: Destroy,
}

// 作为模块直接 include! 的应用可能只使用打印快捷入口。
#[allow(dead_code)]
impl Report<'_> {
    pub const TRUSTED_SCRIPT: i32 = 2;
    pub const REUSE_TRUSTED_HOST: i32 = 4;
    pub const PDF: i32 = 1;
    pub const HTML: i32 = 2;

    pub fn load(&mut self, template: &Path) -> Result<(), String> {
        let path = utf8(template.to_str().ok_or("模板路径必须能转换为 UTF-8")?)?;
        let load = unsafe { self.runtime.symbol::<Text>(b"ar_load\0")? };
        self.runtime
            .check(unsafe { load(self.handle, path.as_ptr()) })
    }

    pub fn register_data(&mut self, name: &str, rows: &str) -> Result<(), String> {
        let (name, rows) = (utf8(name)?, utf8(rows)?);
        let register = unsafe { self.runtime.symbol::<Pair>(b"ar_register_data\0")? };
        self.runtime
            .check(unsafe { register(self.handle, name.as_ptr(), rows.as_ptr()) })
    }

    pub fn set_parameter(&mut self, name: &str, value: &str) -> Result<(), String> {
        let (name, value) = (utf8(name)?, utf8(value)?);
        let set = unsafe { self.runtime.symbol::<Pair>(b"ar_set_parameter\0")? };
        self.runtime
            .check(unsafe { set(self.handle, name.as_ptr(), value.as_ptr()) })
    }

    /// 设置范围不授予执行权。传入 None 清除，跨信任域不得共享。
    pub fn set_host_key(&mut self, scope: Option<&str>) -> Result<(), String> {
        let key = scope.map(utf8).transpose()?;
        let set = unsafe { self.runtime.symbol::<Text>(b"ar_set_host_key\0")? };
        self.runtime.check(unsafe {
            set(
                self.handle,
                key.as_ref().map_or(std::ptr::null(), |s| s.as_ptr()),
            )
        })
    }

    /// 普通模板传 0。可信模板只有显式同时指定两个脚本标志才允许复用宿主。
    pub fn prepare(&mut self, flags: i32) -> Result<(), String> {
        type Prepare = unsafe extern "system" fn(isize, c_int) -> c_int;
        let prepare = unsafe { self.runtime.symbol::<Prepare>(b"ar_prepare\0")? };
        self.runtime.check(unsafe { prepare(self.handle, flags) })
    }

    /// # Safety
    /// owner 为空或为当前线程持有的顶层窗口，直至同步调用返回。未授权时 flags 传 0。
    pub unsafe fn show_dialog(
        &mut self,
        owner: *mut c_void,
        mode: i32,
        flags: i32,
    ) -> Result<(), String> {
        type Show = unsafe extern "system" fn(isize, *mut c_void, c_int, c_int) -> c_int;
        let show = unsafe { self.runtime.symbol::<Show>(b"ar_show_dialog\0")? };
        self.runtime
            .check(unsafe { show(self.handle, owner, mode, flags) })
    }

    pub fn export_prepared(&self, output: &Path, format: i32) -> Result<(), String> {
        let path = utf8(output.to_str().ok_or("导出路径必须能转换为 UTF-8")?)?;
        let export = unsafe { self.runtime.symbol::<Target>(b"ar_export_prepared\0")? };
        self.runtime
            .check(unsafe { export(self.handle, path.as_ptr(), format) })
    }

    pub fn print(&mut self, queue: Option<&str>, copies: u16) -> Result<(), String> {
        let name = queue.map(utf8).transpose()?;
        let print = unsafe { self.runtime.symbol::<Target>(b"ar_print\0")? };
        self.runtime.check(unsafe {
            print(
                self.handle,
                name.as_ref().map_or(std::ptr::null(), |s| s.as_ptr()),
                copies.into(),
            )
        })
    }

    pub fn close(mut self) -> Result<(), String> {
        let handle = std::mem::take(&mut self.handle);
        self.runtime.check(unsafe { (self.destroy)(handle) })
    }
}

impl Drop for Report<'_> {
    fn drop(&mut self) {
        if self.handle != 0 {
            unsafe { (self.destroy)(self.handle) };
        }
    }
}
