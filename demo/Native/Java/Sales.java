import artsreport.ArtsReport;
import artsreport.Report;
import java.nio.file.Files;
import java.nio.file.Path;

/** 以当前工作目录中的模板和商品数据为例。默认只导出 PDF。 */
public final class Sales {
    public static void main(String[] args) throws Exception {
        if (args.length > 1) throw new IllegalArgumentException("用法：Sales [pdf|html|preview|design|script|print]");
        String action = args.length == 0 ? "pdf" : args[0];
        ArtsReport runtime = ArtsReport.load(Path.of(System.getenv().getOrDefault("ARTSREPORT_RUNTIME_DIR", ".")));
        if (action.equals("script")) {
            System.out.println(runtime.executeScript("return 6*7;"));
            return;
        }

        try (Report report = runtime.create()) {
            report.load(Path.of("hello.artsreport.json"));
            report.registerData("Items", Files.readString(Path.of("items.json")));
            report.setParameter("Caption", "销售清单 · Java");
            switch (action) {
                case "pdf", "html" -> {
                    Path output = Path.of("sales-java." + action);
                    report.prepare(0);
                    report.exportPrepared(output, action.equals("pdf") ? ArtsReport.PDF : ArtsReport.HTML);
                    System.out.println(output.toAbsolutePath());
                }
                case "preview" -> report.showDialog(0, ArtsReport.PREVIEW, 0);
                case "design" -> report.showDialog(0, ArtsReport.DESIGN, ArtsReport.DESIGN_SAMPLE);
                case "print" -> report.print(null, 1);
                default -> throw new IllegalArgumentException("用法：Sales [pdf|html|preview|design|script|print]");
            }
        }
    }
}
