package artsreport;

import java.lang.foreign.MemorySegment;
import java.nio.file.Path;

/** 由 ArtsReport.create 创建。一个实例的操作串行执行，关闭后不能复用。 */
public final class Report implements AutoCloseable {
    private final ArtsReport runtime;
    private long handle;

    Report(ArtsReport runtime, long handle) {
        this.runtime = runtime;
        this.handle = handle;
    }

    private long id() {
        if (handle == 0) throw new IllegalStateException("报表已关闭。");
        return handle;
    }

    public synchronized void load(Path template) {
        runtime.call("ar_load", id(), template.toAbsolutePath().toString());
    }

    public synchronized void registerData(String name, String rowsJson) {
        runtime.call("ar_register_data", id(), name, rowsJson);
    }

    public synchronized void setParameter(String name, String value) {
        runtime.call("ar_set_parameter", id(), name, value);
    }

    /** 仅在可信模板允许共享脚本宿主时指定隔离范围。传 null 清除。 */
    public synchronized void setHostKey(String scope) {
        runtime.call("ar_set_host_key", id(), scope);
    }

    public synchronized void prepare(int flags) {
        runtime.call("ar_prepare", id(), flags);
    }

    /** 窗口关闭后返回。使用非零 HWND 时须在拥有该窗口的线程调用。 */
    public synchronized void showDialog(long owner, int mode, int flags) {
        runtime.call("ar_show_dialog", id(), MemorySegment.ofAddress(owner), mode, flags);
    }

    public synchronized void exportPrepared(Path output, int format) {
        runtime.call("ar_export_prepared", id(), output.toAbsolutePath().toString(), format);
    }

    /** 实际提交作业，printer 为 null 时使用模板或系统默认打印机。 */
    public synchronized void print(String printer, int copies) {
        runtime.call("ar_print", id(), printer, copies);
    }

    @Override public synchronized void close() {
        if (handle == 0) return;
        runtime.call("ar_destroy", handle);
        handle = 0;
    }
}
