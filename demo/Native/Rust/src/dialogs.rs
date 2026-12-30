//! Windows 的文件、打印公共对话框。取消选择和调用失败分别返回。
use super::report::Print;
use std::{mem::size_of, slice};
use windows_sys::{
    w,
    Win32::{
        Foundation::{GlobalFree, HGLOBAL, HWND},
        System::Memory::{GlobalLock, GlobalSize, GlobalUnlock},
        UI::Controls::Dialogs::*,
    },
};

fn canceled<T>() -> Result<Option<T>, String> {
    let error = unsafe { CommDlgExtendedError() };
    match error {
        0 => Ok(None),
        PDERR_NODEFAULTPRN | PDERR_NODEVICES => Err("未找到可用的打印机，未提交打印。".into()),
        _ => Err(format!("无法打开系统对话框（错误码 0x{error:04X}）。")),
    }
}

/// <summary>选择本地报表文件，不改变工作目录，取消时保留原选择。</summary>
pub(super) fn choose_file(owner: HWND) -> Result<Option<String>, String> {
    let mut path = vec![0u16; 32768];
    let mut dialog = OPENFILENAMEW {
        lStructSize: size_of::<OPENFILENAMEW>() as u32,
        hwndOwner: owner,
        lpstrTitle: w!("选择报表文件"),
        lpstrFilter: w!("报表文件 (*.json;*.xml;*.frx)\0*.json;*.xml;*.frx\0"),
        lpstrFile: path.as_mut_ptr(),
        nMaxFile: path.len() as u32,
        Flags: OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR,
        ..Default::default()
    };
    if unsafe { GetOpenFileNameW(&mut dialog) } == 0 {
        return canceled();
    }
    let end = path
        .iter()
        .position(|&ch| ch == 0)
        .ok_or("文件路径过长。")?;
    String::from_utf16(&path[..end])
        .map(Some)
        .map_err(|_| "文件路径包含无效字符。".into())
}

/// <summary>确认后读取所选队列和份数。禁用无法转交给原生打印接口的页面范围和打印到文件选项。</summary>
pub(super) fn choose_printer(owner: HWND) -> Result<Option<Print>, String> {
    let mut dialog = PRINTDLGW {
        lStructSize: size_of::<PRINTDLGW>() as u32,
        hwndOwner: owner,
        Flags: PD_NOSELECTION | PD_NOPAGENUMS | PD_HIDEPRINTTOFILE | PD_DISABLEPRINTTOFILE,
        nCopies: 1,
        ..Default::default()
    };
    unsafe {
        let result = if PrintDlgW(&mut dialog) == 0 {
            canceled()
        } else {
            device_name(dialog.hDevNames).map(|name| Some(Print::Selected(name, dialog.nCopies)))
        };
        GlobalFree(dialog.hDevNames);
        GlobalFree(dialog.hDevMode);
        result
    }
}

// DEVNAMES 的偏移以 UTF-16 字符为单位。在锁定的系统内存范围内复制队列名。
unsafe fn device_name(handle: HGLOBAL) -> Result<String, String> {
    let error = "无法读取选中的打印机，未提交打印。";
    if handle.is_null() || GlobalSize(handle) < size_of::<DEVNAMES>() {
        return Err(error.into());
    }
    let data = GlobalLock(handle).cast::<DEVNAMES>();
    if data.is_null() {
        return Err(error.into());
    }
    let buffer = slice::from_raw_parts(data.cast::<u16>(), GlobalSize(handle) / 2);
    let name = buffer
        .get((*data).wDeviceOffset as usize..)
        .and_then(|s| s.iter().position(|&ch| ch == 0).map(|end| &s[..end]))
        .and_then(|s| String::from_utf16(s).ok())
        .filter(|name| !name.trim().is_empty());
    GlobalUnlock(handle);
    name.ok_or_else(|| error.into())
}
