//! report.rc 定义布局。新运行时在 UI 线程打开模态窗口，旧宿主和打印操作继续使用后台线程。
use crate::{
    dialogs,
    host::Mode,
    report::{self, Print},
    runtime::{self, Runtime},
};
use std::{
    cell::{Cell, RefCell},
    path::PathBuf,
    ptr::{null, null_mut},
    thread::{self, JoinHandle},
};
use windows_sys::Win32::{
    Foundation::{HWND, LPARAM, WPARAM},
    Graphics::Gdi::UpdateWindow,
    System::{
        Com::{CoInitializeEx, CoUninitialize, COINIT_APARTMENTTHREADED},
        LibraryLoader::GetModuleHandleW,
    },
    UI::{
        HiDpi::{SetProcessDpiAwarenessContext, DPI_AWARENESS_CONTEXT_SYSTEM_AWARE},
        Input::KeyboardAndMouse::{EnableWindow, IsWindowEnabled, SetFocus},
        WindowsAndMessaging::*,
    },
};

const VERIFY: u32 = WM_APP + 121;
const FILE: i32 = 101;
const CHOOSE: i32 = 102;
const DESIGN: i32 = 103;
const PREVIEW: i32 = 104;
const PRINT: i32 = 105;
const SILENT: i32 = 106;
const STATUS: i32 = 107;

type Outcome = Result<(String, Option<PathBuf>), String>;

struct Form {
    initial: PathBuf,
    verify: bool,
    modal: Cell<bool>,
    job: RefCell<Option<JoinHandle<Outcome>>>,
}

/// <summary>在当前线程运行模态主窗体，不查询打印机或启动其他窗口。</summary>
pub(super) fn run(verify: bool) -> Result<(), String> {
    let form = Form {
        initial: report::prepare_sample()?,
        verify,
        modal: Cell::new(false),
        job: RefCell::new(None),
    };
    unsafe {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_SYSTEM_AWARE);
        if CoInitializeEx(null(), COINIT_APARTMENTTHREADED as u32) < 0 {
            return Err("初始化 Windows 桌面环境失败。".into());
        }
        let result = DialogBoxParamW(
            GetModuleHandleW(null()),
            100 as *const u16,
            null_mut(),
            Some(dialog_proc),
            &form as *const Form as LPARAM,
        );
        let error = std::io::Error::last_os_error();
        CoUninitialize();
        if result == -1 {
            return Err(format!("无法打开报表窗口：{error}"));
        }
        if result != 0 {
            return Err("双运行时验收失败，请查看 runtime-check.txt。".into());
        }
    }
    Ok(())
}

unsafe extern "system" fn dialog_proc(hwnd: HWND, message: u32, w: WPARAM, l: LPARAM) -> isize {
    if message == WM_INITDIALOG {
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, l);
        let form = &*(l as *const Form);
        set_text(hwnd, FILE, &form.initial.to_string_lossy());
        SetFocus(GetDlgItem(hwnd, PREVIEW));
        if form.verify {
            // 主窗口必须在同步模态验收开始前完成初次显示。
            ShowWindow(hwnd, SW_SHOW);
            UpdateWindow(hwnd);
            if PostMessageW(hwnd, VERIFY, 0, 0) == 0 {
                EndDialog(hwnd, 1);
            }
        }
        return 0;
    }
    // DialogBoxParamW 返回前 form 始终存活，只有本窗口线程读取它。
    let Some(form) = (GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *const Form).as_ref() else {
        return 0;
    };
    let id = (w & 0xffff) as i32;
    let busy = form.modal.get() || form.job.borrow().is_some();
    match message {
        VERIFY if form.verify && !busy => {
            let result = form.verify_runtime(hwnd);
            EndDialog(hwnd, if result.is_ok() { 0 } else { 1 });
        }
        WM_COMMAND if form.verify => return 1,
        WM_CLOSE | WM_COMMAND if message == WM_CLOSE || id == IDCANCEL => {
            if busy {
                set_text(
                    hwnd,
                    STATUS,
                    "操作尚未结束，请先关闭报表窗口或等待打印提交完成。",
                );
            } else {
                EndDialog(hwnd, 0);
            }
        }
        WM_COMMAND
            if !busy && w >> 16 == BN_CLICKED as usize && (CHOOSE..=SILENT).contains(&id) =>
        {
            if let Err(error) = form.clicked(hwnd, id) {
                set_text(hwnd, STATUS, &error);
            }
        }
        WM_TIMER if w == 1 && !form.modal.get() && busy => form.poll(hwnd),
        _ => return 0,
    }
    1
}

fn set_text(hwnd: HWND, id: i32, text: &str) {
    let value: Vec<u16> = text.encode_utf16().chain([0]).collect();
    unsafe {
        SetDlgItemTextW(hwnd, id, value.as_ptr());
    }
}

fn selected_path(hwnd: HWND) -> Result<PathBuf, String> {
    let mut buffer = vec![0u16; 32768];
    let length = unsafe { GetDlgItemTextW(hwnd, FILE, buffer.as_mut_ptr(), buffer.len() as i32) };
    let path =
        String::from_utf16(&buffer[..length as usize]).map_err(|_| "文件路径包含无效字符。")?;
    report::resolve(&path)
}

impl Form {
    /// 验收固定脚本的进程归属，两个真实产品窗口由外部观察者核对并关闭。
    fn verify_runtime(&self, hwnd: HWND) -> Result<(), String> {
        use std::io::Write;
        let exe = std::env::current_exe().map_err(|e| e.to_string())?;
        let path = exe.with_file_name("runtime-check.txt");
        let mut log = std::fs::File::create(path).map_err(|e| e.to_string())?;
        let mut line = |value: &str| writeln!(log, "{value}").map_err(|e| e.to_string());
        let result = (|| -> Result<(), String> {
            let app = std::process::id();
            line(&format!("appPid={app}"))?;
            let runtime = Runtime::current()?.ok_or("缺少 ArtsReport.Runtime.dll。")?;
            let jit = match runtime.capabilities()? & (runtime::JIT | runtime::AOT) {
                runtime::JIT => true,
                runtime::AOT => false,
                _ => return Err("无法判断运行时模式。".into()),
            };
            line(if jit { "mode=JIT" } else { "mode=AOT" })?;
            let text = runtime.execute_script("return System.Environment.ProcessId;")?;
            line(&format!("scriptPid={text}"))?;
            let pid = text.parse::<u32>().map_err(|_| "脚本结果不是进程号。")?;
            if pid == 0 || (pid == app) != jit {
                return Err("脚本进程与运行时模式不符。".into());
            }
            for (step, id) in [("preview", PREVIEW), ("design", DESIGN)] {
                line(&format!("{step}=started"))?;
                self.clicked(hwnd, id)?;
                if unsafe { IsWindowEnabled(hwnd) } == 0 {
                    return Err(format!("{step} 结束后主窗口仍被禁用。"));
                }
                line(&format!("{step}=completed"))?;
            }
            Ok(())
        })();
        match &result {
            Ok(()) => line("PASS")?,
            Err(error) => line(&format!("FAIL {error}"))?,
        }
        result
    }

    fn clicked(&self, hwnd: HWND, id: i32) -> Result<(), String> {
        set_text(hwnd, STATUS, "");
        match id {
            CHOOSE => self.on_select_file(hwnd),
            DESIGN => self.on_design(hwnd),
            PREVIEW => self.on_preview(hwnd),
            PRINT => self.on_print(hwnd),
            SILENT => self.on_silent_print(hwnd),
            _ => Ok(()),
        }
    }

    fn on_select_file(&self, hwnd: HWND) -> Result<(), String> {
        if let Some(path) = dialogs::choose_file(hwnd)? {
            set_text(hwnd, FILE, &path);
        }
        Ok(())
    }

    fn show_modal(
        &self,
        hwnd: HWND,
        runtime: &Runtime,
        mode: i32,
        path: &std::path::Path,
    ) -> Result<(), String> {
        let rows = report::sample_items(path)?;
        // DLL 自行禁用和恢复主窗口。保护重入期间的消息分派，防止重复提交。
        self.modal.set(true);
        let outcome = unsafe { runtime.show_dialog(hwnd, mode, path, rows.as_deref()) };
        self.modal.set(false);
        outcome
    }

    fn on_design(&self, hwnd: HWND) -> Result<(), String> {
        let path = selected_path(hwnd)?;
        if let Some(runtime) = Runtime::current()? {
            return self.show_modal(hwnd, runtime, runtime::DESIGN, &path);
        }
        self.start(hwnd, "正在设计报表…", move || {
            let saved = report::open(path, Mode::Design)?;
            let status = if saved.is_some() {
                "报表已保存。"
            } else {
                "设计器已关闭。"
            };
            Ok((status.into(), saved))
        })
    }

    fn on_preview(&self, hwnd: HWND) -> Result<(), String> {
        let path = selected_path(hwnd)?;
        if let Some(runtime) = Runtime::current()? {
            return self.show_modal(hwnd, runtime, runtime::PREVIEW, &path);
        }
        self.start(hwnd, "正在预览报表…", move || {
            report::open(path, Mode::Preview)?;
            Ok(("预览已关闭。".into(), None))
        })
    }

    fn on_print(&self, hwnd: HWND) -> Result<(), String> {
        let path = selected_path(hwnd)?;
        let Some(job) = dialogs::choose_printer(hwnd)? else {
            set_text(hwnd, STATUS, "已取消，未提交打印。");
            return Ok(());
        };
        self.start(hwnd, "正在提交打印…", move || {
            Ok((job.run(path)?, None))
        })
    }

    fn on_silent_print(&self, hwnd: HWND) -> Result<(), String> {
        let path = selected_path(hwnd)?;
        self.start(hwnd, "正在提交打印…", move || {
            Ok((Print::Silent.run(path)?, None))
        })
    }

    fn start(
        &self,
        hwnd: HWND,
        status: &str,
        work: impl FnOnce() -> Outcome + Send + 'static,
    ) -> Result<(), String> {
        if unsafe { SetTimer(hwnd, 1, 100, None) } == 0 {
            return Err("无法启动窗口计时器。".into());
        }
        let handle = thread::Builder::new().spawn(work).map_err(|e| {
            unsafe {
                KillTimer(hwnd, 1);
            }
            format!("无法启动报表任务：{e}")
        })?;
        self.job.replace(Some(handle));
        set_enabled(hwnd, false);
        set_text(hwnd, STATUS, status);
        Ok(())
    }

    fn poll(&self, hwnd: HWND) {
        if !self
            .job
            .borrow()
            .as_ref()
            .is_some_and(JoinHandle::is_finished)
        {
            return;
        }
        unsafe {
            KillTimer(hwnd, 1);
        }
        let Some(handle) = self.job.take() else {
            return;
        };
        match handle
            .join()
            .unwrap_or_else(|_| Err("报表任务异常退出。".into()))
        {
            Ok((status, saved)) => {
                if let Some(file) = saved {
                    set_text(hwnd, FILE, &file.to_string_lossy());
                }
                set_text(hwnd, STATUS, &status);
            }
            Err(error) => set_text(hwnd, STATUS, &error),
        }
        set_enabled(hwnd, true);
        unsafe {
            SetFocus(GetDlgItem(hwnd, PREVIEW));
        }
    }
}

fn set_enabled(hwnd: HWND, enabled: bool) {
    for id in FILE..=SILENT {
        unsafe {
            EnableWindow(GetDlgItem(hwnd, id), enabled.into());
        }
    }
}
