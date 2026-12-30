// Package artsreport 通过标准库 syscall 调用 Windows x64 的 ArtsReport C ABI v1。
package artsreport

import (
	"bytes"
	"errors"
	"fmt"
	"path/filepath"
	"runtime"
	"sync"
	"syscall"
	"unicode/utf8"
	"unsafe"
)

const (
	AOT     = 1
	JIT     = 2
	Scripts = 4
	Desktop = 8

	Preview          = 1
	Design           = 2
	DesignSample     = 1
	TrustedScript    = 2
	ReuseTrustedHost = 4

	PDF        = 1
	HTML       = 2
	bufferSize = 65536
)

// Runtime 在进程内只装载一次，所有函数与模块保持相同寿命。
type Runtime struct {
	functions map[string]*syscall.Proc
}

var (
	loadMu     sync.Mutex
	loadedPath string
	current    *Runtime
)

// Load 从可信目录解析全部 14 个导出符号，不在运行期间卸载 Native AOT 模块。
func Load(directory string) (*Runtime, error) {
	file, err := filepath.Abs(filepath.Join(directory, "ArtsReport.Runtime.dll"))
	if err != nil {
		return nil, err
	}
	loadMu.Lock()
	defer loadMu.Unlock()
	if loadedPath != "" && loadedPath != file {
		return nil, errors.New("切换报表运行时请重启进程")
	}
	if current != nil {
		return current, nil
	}

	dll, err := syscall.LoadDLL(file)
	if err != nil {
		return nil, err
	}
	loadedPath = file
	r := &Runtime{functions: make(map[string]*syscall.Proc)}
	for _, name := range []string{
		"ar_capabilities", "ar_last_error", "ar_execute_script", "ar_dialog",
		"ar_create", "ar_load", "ar_register_data", "ar_set_parameter", "ar_set_host_key",
		"ar_prepare", "ar_show_dialog", "ar_export_prepared", "ar_print", "ar_destroy",
	} {
		proc, err := dll.FindProc(name)
		if err != nil {
			return nil, err
		}
		r.functions[name] = proc
	}
	features, err := r.Capabilities()
	if err != nil {
		return nil, err
	}
	if features&AOT != 0 {
		// 外部程序可以与运行时放在不同目录。旧版 AOT 需要按绝对路径预加载图形依赖。
		for _, name := range []string{"libSkiaSharp.dll", "libHarfBuzzSharp.dll"} {
			if _, err := syscall.LoadDLL(filepath.Join(filepath.Dir(file), name)); err != nil {
				return nil, err
			}
		}
	}
	current = r
	return current, nil
}

// Error 保留运行时的状态码与同一线程上读取的 UTF-8 诊断。
type Error struct {
	Code      int
	Operation string
	Message   string
}

func (e *Error) Error() string {
	return fmt.Sprintf("%s (%d) %s", e.Operation, e.Code, e.Message)
}

// lastError 必须在失败的系统调用返回后、解锁 OS 线程前读取。
func (r *Runtime) lastError() string {
	buf := make([]byte, bufferSize)
	code, _, _ := r.functions["ar_last_error"].Call(uintptr(unsafe.Pointer(&buf[0])), uintptr(len(buf)))
	if code != 0 {
		return fmt.Sprintf("错误信息读取失败 (%d)", code)
	}
	text, _, _ := bytes.Cut(buf, []byte{0})
	return string(text)
}

// invoke 固定参数和线程，错误不会因 Go 调度或另一次调用而丢失。
func (r *Runtime) invoke(name string, args ...any) (int, error) {
	var pins runtime.Pinner
	defer pins.Unpin()
	values := make([]uintptr, len(args))
	for i, arg := range args {
		switch value := arg.(type) {
		case nil:
			values[i] = 0
		case int:
			if value < -1<<31 || value > 1<<31-1 {
				return 0, errors.New("参数超出 C int 范围")
			}
			values[i] = uintptr(value)
		case uintptr:
			values[i] = value
		case *uintptr:
			pins.Pin(value)
			values[i] = uintptr(unsafe.Pointer(value))
		case []byte:
			pins.Pin(&value[0])
			values[i] = uintptr(unsafe.Pointer(&value[0]))
		case string:
			if !utf8.ValidString(value) {
				return 0, errors.New("输入不是 UTF-8")
			}
			p, err := syscall.BytePtrFromString(value)
			if err != nil {
				return 0, fmt.Errorf("字符串包含零字节: %w", err)
			}
			pins.Pin(p)
			values[i] = uintptr(unsafe.Pointer(p))
		default:
			return 0, fmt.Errorf("未知原生参数类型 %T", arg)
		}
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	result, _, _ := r.functions[name].Call(values...)
	code := int(int32(result))
	if (name == "ar_capabilities" && code > 0) || (name != "ar_capabilities" && code == 0) {
		return code, nil
	}
	return 0, &Error{Code: code, Operation: name, Message: r.lastError()}
}

// Capabilities 返回 AOT、JIT、Scripts 和 Desktop 能力位。
func (r *Runtime) Capabilities() (int, error) {
	return r.invoke("ar_capabilities")
}

// ExecuteScript 只接受显式提供的可信 C#。输出含结束符最大 64 KiB，失败时不重复执行。
func (r *Runtime) ExecuteScript(trustedCode string) (string, error) {
	buf := make([]byte, bufferSize)
	if _, err := r.invoke("ar_execute_script", trustedCode, buf, len(buf)); err != nil {
		return "", err
	}
	end := bytes.IndexByte(buf, 0)
	if end < 0 || !utf8.Valid(buf[:end]) {
		return "", errors.New("脚本返回了无效的 UTF-8 字符串")
	}
	return string(buf[:end]), nil
}

// Dialog 仅打开一次模板窗口。itemsJSON 为空时不传样本，非零 owner 须由当前 OS 线程拥有。
func (r *Runtime) Dialog(owner uintptr, mode int, template, itemsJSON string, flags int) error {
	path, err := filepath.Abs(template)
	if err != nil {
		return err
	}
	_, err = r.invoke("ar_dialog", owner, mode, path, optional(itemsJSON), flags)
	return err
}

func optional(text string) any {
	if text == "" {
		return nil
	}
	return text
}
