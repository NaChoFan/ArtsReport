package artsreport;

import java.lang.foreign.Arena;
import java.lang.foreign.FunctionDescriptor;
import java.lang.foreign.Linker;
import java.lang.foreign.MemoryLayout;
import java.lang.foreign.MemorySegment;
import java.lang.foreign.SymbolLookup;
import java.lang.invoke.MethodHandle;
import java.nio.file.Path;
import java.util.HashMap;
import java.util.Map;

import static java.lang.foreign.ValueLayout.*;

/** Windows x64 C ABI v1。使用 JDK 21 FFM 预览 API，不依赖第三方 JAR。 */
public final class ArtsReport {
    public static final int AOT = 1, JIT = 2, SCRIPTS = 4, DESKTOP = 8;
    public static final int PREVIEW = 1, DESIGN = 2;
    public static final int DESIGN_SAMPLE = 1, TRUSTED_SCRIPT = 2, REUSE_TRUSTED_HOST = 4;
    public static final int PDF = 1, HTML = 2;

    private static final int BUFFER_SIZE = 65536;
    private static ArtsReport current;
    private final Path file;
    private final Map<String, MethodHandle> functions = new HashMap<>();

    /** 从一个可信目录加载全部入口。原生模块保留到进程结束，不跨运行时交换报表句柄。 */
    public static synchronized ArtsReport load(Path directory) {
        Path file = directory.resolve("ArtsReport.Runtime.dll").toAbsolutePath().normalize();
        if (current == null) current = new ArtsReport(file);
        if (!current.file.equals(file)) throw new IllegalStateException("切换运行时请重启进程。");
        return current;
    }

    private ArtsReport(Path file) {
        if (ADDRESS.byteSize() != 8 || !System.getProperty("os.name").startsWith("Windows"))
            throw new UnsupportedOperationException("需要 Windows x64 JDK 21。");
        this.file = file;
        // v1 的 intptr_t 在 Windows x64 上为 64 位。输出指针和字符串使用 ADDRESS。
        SymbolLookup dll = SymbolLookup.libraryLookup(file, Arena.global());
        bind(dll, "ar_capabilities");
        bind(dll, "ar_last_error", ADDRESS, JAVA_INT);
        bind(dll, "ar_execute_script", ADDRESS, ADDRESS, JAVA_INT);
        bind(dll, "ar_dialog", ADDRESS, JAVA_INT, ADDRESS, ADDRESS, JAVA_INT);
        bind(dll, "ar_create", ADDRESS);
        bind(dll, "ar_load", JAVA_LONG, ADDRESS);
        bind(dll, "ar_register_data", JAVA_LONG, ADDRESS, ADDRESS);
        bind(dll, "ar_set_parameter", JAVA_LONG, ADDRESS, ADDRESS);
        bind(dll, "ar_set_host_key", JAVA_LONG, ADDRESS);
        bind(dll, "ar_prepare", JAVA_LONG, JAVA_INT);
        bind(dll, "ar_show_dialog", JAVA_LONG, ADDRESS, JAVA_INT, JAVA_INT);
        bind(dll, "ar_export_prepared", JAVA_LONG, ADDRESS, JAVA_INT);
        bind(dll, "ar_print", JAVA_LONG, ADDRESS, JAVA_INT);
        bind(dll, "ar_destroy", JAVA_LONG);
        if ((capabilities() & AOT) != 0) {
            // java.exe 通常与运行时不在同一目录，显式绑定同版图形依赖，避免依赖系统 PATH。
            for (String name : new String[]{"libSkiaSharp.dll", "libHarfBuzzSharp.dll"})
                SymbolLookup.libraryLookup(file.resolveSibling(name), Arena.global());
        }
    }

    private void bind(SymbolLookup dll, String name, MemoryLayout... args) {
        MemorySegment symbol = dll.find(name).orElseThrow(() -> new UnsatisfiedLinkError(name));
        functions.put(name, Linker.nativeLinker().downcallHandle(symbol, FunctionDescriptor.of(JAVA_INT, args)));
    }

    private int invoke(String name, Object... args) {
        // 错误槽属于原生线程。虚拟线程在两次 ABI 调用之间可能迁移。
        if (Thread.currentThread().isVirtual()) throw new IllegalStateException("请在 Java 平台线程调用原生 SDK。");
        try {
            return (int) functions.get(name).invokeWithArguments(args);
        } catch (RuntimeException | Error error) {
            throw error;
        } catch (Throwable error) {
            throw new IllegalStateException(name, error);
        }
    }

    /** 返回调用线程上的原生诊断。调用失败时 SDK 会立即读取，不需要重试原操作。 */
    public String lastError() {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment buffer = arena.allocate(BUFFER_SIZE);
            int code = invoke("ar_last_error", buffer, BUFFER_SIZE);
            return code == 0 ? buffer.getUtf8String(0) : "无法读取错误信息，错误码 " + code;
        }
    }

    public int capabilities() {
        int features = invoke("ar_capabilities");
        if (features <= 0) throw new IllegalStateException(lastError());
        return features;
    }

    // 每次调用的字符串只在当前作用域内生效，null 对应可选的原生空指针。
    void call(String name, Object... args) {
        try (Arena arena = Arena.ofConfined()) {
            for (int i = 0; i < args.length; i++) {
                if (args[i] == null) args[i] = MemorySegment.NULL;
                else if (args[i] instanceof String text) {
                    if (text.indexOf('\0') >= 0) throw new IllegalArgumentException("输入含有零字符。");
                    args[i] = arena.allocateUtf8String(text);
                }
            }
            int code = invoke(name, args);
            if (code != 0) throw new IllegalStateException(name + " (" + code + ") " + lastError());
        }
    }

    /** 只执行显式提供的可信 C#。输出超过 64 KiB 时原调用可能已经执行，不自动重放。 */
    public String executeScript(String trustedCode) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment output = arena.allocate(BUFFER_SIZE);
            call("ar_execute_script", trustedCode, output, BUFFER_SIZE);
            return output.getUtf8String(0);
        }
    }

    /** 单次窗口入口。owner 为调用线程的顶层 HWND 或零。 */
    public void dialog(long owner, int mode, Path template, String items, int flags) {
        call("ar_dialog", MemorySegment.ofAddress(owner), mode, template.toAbsolutePath().toString(), items, flags);
    }

    /** 创建由调用方通过 try-with-resources 管理的独占报表。 */
    public Report create() {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment handle = arena.allocate(JAVA_LONG);
            call("ar_create", handle);
            return new Report(this, handle.get(JAVA_LONG, 0));
        }
    }
}
