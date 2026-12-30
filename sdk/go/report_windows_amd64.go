package artsreport

import (
	"errors"
	"path/filepath"
	"sync"
)

// Report 封装原生报表。请使用指针传递，完成后调用 Close。
type Report struct {
	mu      sync.Mutex
	runtime *Runtime
	handle  uintptr
}

// Create 建立没有数据和脚本授权的独占报表句柄。
func (r *Runtime) Create() (*Report, error) {
	var handle uintptr
	if _, err := r.invoke("ar_create", &handle); err != nil {
		return nil, err
	}
	return &Report{runtime: r, handle: handle}, nil
}

func (report *Report) call(operation string, args ...any) error {
	if !report.mu.TryLock() {
		return errors.New("报表正在使用，请勿并发或重入调用")
	}
	defer report.mu.Unlock()
	if report.handle == 0 {
		if operation == "ar_destroy" {
			return nil
		}
		return errors.New("报表已关闭")
	}
	_, err := report.runtime.invoke(operation, append([]any{report.handle}, args...)...)
	if err == nil && operation == "ar_destroy" {
		report.handle = 0
	}
	return err
}

// Load 加载 JSON、XML 或 FRX 模板。
func (report *Report) Load(template string) error {
	path, err := filepath.Abs(template)
	if err != nil {
		return err
	}
	return report.call("ar_load", path)
}

// RegisterData 绑定具名表，每行是一个 JSON 对象。
func (report *Report) RegisterData(name, rowsJSON string) error {
	return report.call("ar_register_data", name, rowsJSON)
}

// SetParameter 设置文本参数。
func (report *Report) SetParameter(name, value string) error {
	return report.call("ar_set_parameter", name, value)
}

// SetHostKey 设置可信脚本复用范围，空字符串清除。该方法本身不授予脚本权限。
func (report *Report) SetHostKey(scope string) error {
	return report.call("ar_set_host_key", optional(scope))
}

// Prepare 生成本次准备页。默认传 0，不允许执行模板脚本。
func (report *Report) Prepare(flags int) error { return report.call("ar_prepare", flags) }

// ShowDialog 同步显示窗口。若传入非零 HWND，须在创建窗口前即锁定该 OS 线程。
func (report *Report) ShowDialog(owner uintptr, mode, flags int) error {
	return report.call("ar_show_dialog", owner, mode, flags)
}

// ExportPrepared 将准备页导出为 PDF 或 HTML，保留已存在的文件。
func (report *Report) ExportPrepared(output string, format int) error {
	path, err := filepath.Abs(output)
	if err != nil {
		return err
	}
	return report.call("ar_export_prepared", path, format)
}

// Print 实际提交一次打印请求，空队列名沿用模板或系统默认设置。
func (report *Report) Print(printer string, copies int) error {
	return report.call("ar_print", optional(printer), copies)
}

// Close 释放报表句柄，重复关闭不再调用原生接口。
func (report *Report) Close() error { return report.call("ar_destroy") }
