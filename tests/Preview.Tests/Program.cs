using System.IO.Compression;
using System.Diagnostics;
using System.Text.Json;
using WinTools.Services;

void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
// PSD header, a one-byte resource with even padding, and the thumbnail resource (1036).
using (var psd = new MemoryStream(Convert.FromHexString(
    "384250530001000000000000000300000064000000A000080003" +
    "000000000000003C3842494D00010178000000012A00" +
    "3842494D040C00000000002100000001000000000000000000000000000000000000000500180001FFD8FFFFD900")))
{
    var info = DesignPreviewReader.ReadPsdInfo(psd, default);
    Require(info is { Width: 160, Height: 100 } && info.Thumbnail?.SequenceEqual(Convert.FromHexString("FFD8FFFFD9")) == true,
        "PSD thumbnail after a padded image resource was not found");
    using var truncated = new MemoryStream(psd.ToArray()[..^1]);
    Require(DesignPreviewReader.ReadPsdInfo(truncated, default)?.Thumbnail == null, "Truncated PSD image resource was accepted");
    try
    {
        psd.Position = 0;
        DesignPreviewReader.ReadPsdInfo(psd, new CancellationToken(canceled: true));
        throw new Exception("Canceled PSD read was not stopped");
    }
    catch (OperationCanceledException) { }
}
foreach (var (compression, payload) in new[]
{
    ("0000", "C80A641E0508"),
    ("0001", "00030003000301C80A01641E010508"),
    ("0002", CompressPsdRows("C80A641E0508")),
    ("0003", CompressPsdRows("C84264BA0503"))
})
{
    using var psd = new MemoryStream(Convert.FromHexString(
        "3842505300010000000000000003000000010000000200080003" +
        "000000000000000000000000" + compression + payload));
    var info = DesignPreviewReader.ReadPsdInfo(psd, default)!;
    var image = DesignPreviewReader.ReadPsdComposite(psd, info, default);
    Require(image is { Width: 2, Height: 1 } && image.Pixels.SequenceEqual(Convert.FromHexString("0564C8FF081E0AFF")),
        "PSD composite channels or compression were decoded incorrectly: " + compression);
}
static string CompressPsdRows(string hex)
{
    using var output = new MemoryStream();
    using (var zip = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        zip.Write(Convert.FromHexString(hex));
    return Convert.ToHexString(output.ToArray());
}
using (var psd = new MemoryStream(Convert.FromHexString(
    "3842505300010000000000000001000000010000000200100001" +
    "0000000000000000000000000003" + CompressPsdRows("12FF3301"))))
{
    var image = DesignPreviewReader.ReadPsdComposite(psd, DesignPreviewReader.ReadPsdInfo(psd, default)!, default);
    Require(image?.Pixels.SequenceEqual(Convert.FromHexString("121212FF464646FF")) == true,
        "16-bit PSD prediction or grayscale expansion failed");
}
using (var psd = new MemoryStream(Convert.FromHexString(
    "3842505300010000000000000003000000010000000200080003" +
    "00000000000000123842494D0421000000000005000000010000" +
    "000000000000C80A641E0508")))
{
    var info = DesignPreviewReader.ReadPsdInfo(psd, default);
    Require(info is { CompositeOffset: -1 } && DesignPreviewReader.ReadPsdComposite(psd, info, default) == null,
        "PSD without a real merged image should not replace its thumbnail");
}
using (var ai = new MemoryStream("%PDF-1.7\n"u8.ToArray()))
    Require(DesignPreviewReader.HasPdfHeader(ai), "PDF-based Illustrator header was not recognized");
using (var eps = new MemoryStream("%!PS-Adobe-3.0"u8.ToArray()))
    Require(!DesignPreviewReader.HasPdfHeader(eps), "PostScript was mistaken for PDF");
var csv = PreviewDataReader.ParseDelimited("name,note\r\nalpha,\"one\r\ntwo,\"\"quoted\"\"\"\r\nbeta,\r\n", ',');
Require(csv.Rows.Count == 3 && csv.Rows[1][1] == "one\r\ntwo,\"quoted\"" && csv.Rows[2][1] == "", "Quoted CSV records or trailing empty cells lost");
var incomplete = PreviewDataReader.ParseDelimited("a,b\n\"unfinished", ',', true);
Require(incomplete.Truncated && incomplete.Rows.Count == 1, "Truncated record presented as complete");
try { PreviewDataReader.ParseDelimited("a,\"broken", ','); throw new Exception("Invalid CSV accepted"); }
catch (FormatException) { }
var many = PreviewDataReader.ParseDelimited(string.Join('\n', Enumerable.Range(0, 2000)), ',');
Require(many.Rows.Count == 1000 && many.Truncated, "Row budget not enforced");
var blocks = MarkdownPreviewParser.Parse("# Title\n\nParagraph with **bold**\nwrap here\n\n```cs\n# not a heading\n```\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n- [x] done\n> quote\n");
Require(blocks.Count == 6 && blocks[0].Kind == "heading" && blocks[1].Text.Contains("wrap here")
    && blocks[2].Kind == "code" && blocks[2].Text == "# not a heading" && blocks[3].Kind == "table"
    && blocks[4].Text.StartsWith("☑"), "Markdown block parsing failed");
Require(MarkdownPreviewParser.Parse("Heading\n===")[0].Kind == "heading", "Setext heading failed");
Require(MarkdownPreviewParser.Parse("first  \nsecond")[0].Text == "first\nsecond", "Markdown hard break lost");
foreach (var work in new[] { (360d, 240d), (1536d, 824d), (2560d, 1400d) })
{
    var fit = PreviewLayoutPolicy.Fit(10000, 10000, work.Item1, work.Item2);
    Require(fit.Width > 0 && fit.Height > 0 && fit.Width < work.Item1 && fit.Height < work.Item2, "Preview exceeds work area");
}
Require(PreviewLayoutPolicy.FitContent(16, 16, 24, 44, 1536, 824, false) == (600, 400),
    "Tiny image collapsed the preview window");
var largeWide = PreviewLayoutPolicy.FitContent(16000, 9000, 24, 44, 3840, 2160, false, tightAspect: true);
var largeTall = PreviewLayoutPolicy.FitContent(9000, 16000, 24, 44, 3840, 2160, true, tightAspect: true);
Require(largeWide.Width > 1100 && largeWide.Width < 3840 && largeTall.Height > 760 && largeTall.Height < 2160,
    "Large image or PDF did not scale up within work area");
// Square video should fill height up to screen bounds without adding horizontal black bars.
var squareVideo = PreviewLayoutPolicy.FitContent(480, 480, 40, 100, 1536, 824, upscale: true, tightAspect: true);
Require(Math.Abs((squareVideo.Width - 40) - (squareVideo.Height - 100)) < 1 && squareVideo.Height > 740 && squareVideo.Height < 824,
    $"Square video left side bars or did not enlarge: {squareVideo}");
// Portrait 9:16 video should keep its narrow aspect ratio instead of stretching to 600 DIP wide.
var portraitVideo = PreviewLayoutPolicy.FitContent(1080, 1920, 40, 100, 1536, 824, upscale: true, tightAspect: true);
Require(portraitVideo.Width < 500 && Math.Abs((portraitVideo.Width - 40) / (portraitVideo.Height - 100) - 9.0 / 16.0) < 0.01,
    $"Portrait video left side bars: {portraitVideo}");
// Word / PDF A4 portrait should stay comfortably wide for reading while staying inside screen bounds.
var wordDoc = PreviewLayoutPolicy.FitContent(595, 842, 56, 52, 1536, 824, upscale: true, tightAspect: false, minWidth: PreviewLayoutPolicy.DocumentMinWidth);
Require(wordDoc.Width >= 780 && wordDoc.Height > 740 && wordDoc.Height < 824,
    $"Word/PDF document size wrong: {wordDoc}");
Require(PreviewLayoutPolicy.ListHeight(3) < 340 && PreviewLayoutPolicy.ListHeight(2000) < 820, "Small ZIP or long list height wrong");
// Compare viewport queries against a full-scan oracle across varied page sizes and gaps.
var random = new Random(2401);
var pageTops = new double[10_000];
var pageHeights = new double[pageTops.Length];
var documentBottom = 0d;
for (var page = 0; page < pageTops.Length; page++)
{
    pageTops[page] = documentBottom;
    pageHeights[page] = random.Next(80, 2400);
    documentBottom += pageHeights[page] + random.Next(0, 33);
}
int[] NaivePages(double from, double to) => Enumerable.Range(0, pageTops.Length)
    .Where(page => pageTops[page] + pageHeights[page] >= from && pageTops[page] <= to).ToArray();
void CheckPdfRange(double from, double to)
{
    var expected = NaivePages(from, to);
    var range = PdfPageRange.Find(pageTops, pageHeights, from, to);
    Require(Enumerable.Range(range.First, range.Count).SequenceEqual(expected), $"PDF viewport mismatch [{from}, {to}]");
}
foreach (var page in new[] { 0, 1, 20, 4999, 9998, 9999 })
{
    CheckPdfRange(pageTops[page], pageTops[page]);
    CheckPdfRange(pageTops[page] + pageHeights[page], pageTops[page] + pageHeights[page]);
    CheckPdfRange(pageTops[page] - 1, pageTops[page] + pageHeights[page] + 1);
    if (page + 1 < pageTops.Length && pageTops[page + 1] > pageTops[page] + pageHeights[page])
        CheckPdfRange(pageTops[page] + pageHeights[page] + .1, pageTops[page + 1] - .1);
}
CheckPdfRange(-1000, -1);
CheckPdfRange(documentBottom + 1, documentBottom + 2000);
CheckPdfRange(double.NegativeInfinity, double.PositiveInfinity);
Require(PdfPageRange.Find(Array.Empty<double>(), Array.Empty<double>(), 0, 100).IsEmpty, "Empty PDF range is not empty");
Require(PdfPageRange.Find(pageTops, pageHeights, 100, 99).IsEmpty, "Reversed PDF viewport accepted");
Require(PdfPageRange.Find(pageTops, pageHeights, double.NaN, 100).IsEmpty, "NaN PDF viewport accepted");
for (var query = 0; query < 600; query++)
{
    var from = random.NextDouble() * (documentBottom + 4000) - 2000;
    CheckPdfRange(from, from + random.NextDouble() * 6000);
}
// Assert scaling by accesses, not a flaky machine-dependent time threshold.
var countedTops = new CountedList(pageTops);
var countedHeights = new CountedList(pageHeights);
var tailRange = PdfPageRange.Find(countedTops, countedHeights, pageTops[^2], documentBottom);
Require(tailRange.EndExclusive == pageTops.Length && tailRange.Count == 2, "PDF last-page range is wrong");
Require(countedTops.Reads + countedHeights.Reads < 100, "PDF viewport lookup scans the full document");
if (args.Contains("--benchmark-pdf"))
{
    var queries = Enumerable.Range(0, 2000).Select(_ => random.NextDouble() * documentBottom).ToArray();
    long checksum = 0;
    // Warm both paths before collecting elapsed time; do not assert a speed ratio.
    foreach (var from in queries.Take(100))
    {
        checksum += NaivePages(from, from + 1200).Length;
        checksum += PdfPageRange.Find(pageTops, pageHeights, from, from + 1200).Count;
    }
    var originalSamples = new List<double>();
    var optimizedSamples = new List<double>();
    int CountIntersectingNaively(double from, double to)
    {
        var count = 0;
        for (var page = 0; page < pageTops.Length; page++)
            if (pageTops[page] + pageHeights[page] >= from && pageTops[page] <= to) count++;
        return count;
    }
    double MeasurePdf(bool optimized)
    {
        var clock = Stopwatch.StartNew();
        foreach (var from in queries)
            checksum += optimized ? PdfPageRange.Find(pageTops, pageHeights, from, from + 1200).Count : CountIntersectingNaively(from, from + 1200);
        return clock.Elapsed.TotalMicroseconds / queries.Length;
    }
    for (var batch = 0; batch < 9; batch++)
    {
        if (batch % 2 == 0) { originalSamples.Add(MeasurePdf(false)); optimizedSamples.Add(MeasurePdf(true)); }
        else { optimizedSamples.Add(MeasurePdf(true)); originalSamples.Add(MeasurePdf(false)); }
    }
    var report = new { Pages = pageTops.Length, QueriesPerBatch = queries.Length, Batches = 9,
        NaiveMedianMicroseconds = originalSamples.Order().ElementAt(4),
        BinaryMedianMicroseconds = optimizedSamples.Order().ElementAt(4), Checksum = checksum,
        Scope = "Viewport lookup microbenchmark; excludes PDF decoding, image rendering and UI layout" };
    Console.WriteLine("PDF_RANGE_BENCHMARK " + JsonSerializer.Serialize(report));
}
var root = Path.Combine(Path.GetTempPath(), "WinTools-preview-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var zipPath = Path.Combine(root, "sample.zip");
    using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(zip.CreateEntry("docs/sub/readme.txt").Open()); writer.Write("hello");
    }
    var entries = PreviewDataReader.ReadZip(zipPath, CancellationToken.None);
    Require(entries.Count == 3 && entries.Count(e => e.IsDirectory) == 2 && entries.Single(e => !e.IsDirectory).Bytes == 5, "Implicit ZIP directories lost");
    using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
    try { PreviewDataReader.ReadZip(zipPath, cancellation.Token); throw new Exception("ZIP cancellation ignored"); } catch (OperationCanceledException) { }
    var folderStats = PreviewDataReader.ReadFolderStats(root, CancellationToken.None);
    Require(folderStats.Files == 1 && folderStats.Directories == 0 && folderStats.Bytes == new FileInfo(zipPath).Length, "Folder summary changed");
    try { PreviewDataReader.ReadFolderStats(root, cancellation.Token); throw new Exception("Folder scan cancellation ignored"); } catch (OperationCanceledException) { }
    var xlsx = Path.Combine(root, "book.xlsx");
    using (var zip = ZipFile.Open(xlsx, ZipArchiveMode.Create))
    {
        void Add(string name, string text) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
        Add("xl/workbook.xml", "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='Sheet A' r:id='s1'/><sheet name='Empty' r:id='s2'/></sheets></workbook>");
        Add("xl/_rels/workbook.xml.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='s1' Target='worksheets/sheet1.xml'/><Relationship Id='s2' Target='/xl/worksheets/sheet2.xml'/></Relationships>");
        Add("xl/worksheets/sheet1.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row><c r='A1' t='inlineStr'><is><t>left</t></is></c><c r='C1'><v>42</v></c><c r='XFD1'><v>ignored</v></c></row></sheetData></worksheet>");
        Add("xl/worksheets/sheet2.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData/></worksheet>");
    }
    var workbook = OfficeTextExtractor.OpenWorkbook(xlsx, CancellationToken.None);
    var firstSheet = workbook.ReadSheet(0, CancellationToken.None);
    Require(workbook.Sheets.Count == 2 && workbook.Sheets[1].Name == "Empty"
        && firstSheet.Rows[0].SequenceEqual(new[] { "left", "", "42" }) && firstSheet.Truncated
        && workbook.ReadSheet(1, CancellationToken.None).Rows.Count == 0, "Workbook sheets, sparse cells, or column budget failed");
    var pptx = Path.Combine(root, "slides.pptx");
    var docx = Path.Combine(root, "sample.docx");
    using (var zip = ZipFile.Open(docx, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
        writer.Write("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p><w:r><w:t>Heading</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>A</w:t></w:r><w:r><w:t> B</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>C</w:t></w:r></w:p></w:tc></w:tr></w:tbl><w:p><w:r><w:t>Foot</w:t></w:r></w:p></w:body></w:document>");
    }
    Require(OfficeTextExtractor.Extract(docx) == "Heading\nA B\tC\nFoot", "Word paragraph or table row order lost");
    using (var zip = ZipFile.Open(pptx, ZipArchiveMode.Create))
    {
        void Add(string name, string text) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
        Add("ppt/presentation.xml", "<p:presentation xmlns:p='http://schemas.openxmlformats.org/presentationml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><p:sldIdLst><p:sldId r:id='b'/><p:sldId r:id='a'/></p:sldIdLst></p:presentation>");
        Add("ppt/_rels/presentation.xml.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='a' Target='slides/slide1.xml'/><Relationship Id='b' Target='slides/slide2.xml'/></Relationships>");
        Add("ppt/slides/slide1.xml", "<s xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main'><a:t>First XML</a:t></s>");
        Add("ppt/slides/slide2.xml", "<s xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main'><a:t>Second XML</a:t></s>");
    }
    var outline = OfficeTextExtractor.Extract(pptx)!;
    Require(outline.IndexOf("Second XML", StringComparison.Ordinal) < outline.IndexOf("First XML", StringComparison.Ordinal), "PPTX presentation ordering ignored");
    if (args.Length == 1 && !args.Contains("--benchmark-pdf"))
    {
        var destination = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(root)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        File.WriteAllText(Path.Combine(destination, "sample.md"), "# 文件预览规范\n\n这是一段需要**自动换行**的说明文字。" + string.Concat(Enumerable.Repeat("Markdown 应当以阅读方式显示，长段落不应该撑宽整个窗口。", 8)) + "\n\n## 支持的内容\n\n- [x] 段落与列表\n- 引用与代码\n\n> 这是引用。\n\n```csharp\nvar value = \"" + new string('x', 180) + "\";\n```\n\n| 文件 | 方式 |\n| --- | --- |\n| MD | 阅读 |\n| ZIP | 列表 |\n\n[链接](https://example.com) 和 ![示意图](missing.png)");
        File.WriteAllText(Path.Combine(destination, "sample.txt"), "普通文件说明\n\n" + string.Concat(Enumerable.Repeat("长行文字应当在窗口中自动换行。", 40)));
        File.WriteAllText(Path.Combine(destination, "empty.txt"), "");
        File.WriteAllText(Path.Combine(destination, "data.csv"), "name,note,score\nalpha,\"first\nsecond, quoted\",42\nbeta,\"a \"\"quote\"\"\",100\n");
        File.WriteAllText(Path.Combine(destination, "data.json"), "{\"title\":\"示例\",\"items\":[1,2,3]}");
        File.WriteAllText(Path.Combine(destination, "broken.json"), "{not valid JSON");
        File.WriteAllText(Path.Combine(destination, "large.json"), "[\"" + new string('x', 600000) + "\"]");
        File.WriteAllText(Path.Combine(destination, "sample.html"), "<!doctype html><html lang='zh'><meta charset='utf-8'><style>body{font:16px sans-serif;background:#202020;color:#eee;padding:24px}</style><h1>网页预览</h1><input placeholder='输入框快捷键应保留'><p>测试页面</p></html>");
        File.WriteAllBytes(Path.Combine(destination, "sample.blend"), new byte[] { 0, 1, 2 });
        Directory.CreateDirectory(Path.Combine(destination, "sample-folder"));
        File.WriteAllText(Path.Combine(destination, "sample-folder", "readme.txt"), "hello");
        foreach (var name in new[] { "small.zip", "empty.zip" })
        {
            var fixture = Path.Combine(destination, name);
            if (File.Exists(fixture)) File.Delete(fixture);
            using var zip = ZipFile.Open(fixture, ZipArchiveMode.Create);
            if (name == "small.zip") foreach (var filename in new[] { "readme.txt", "photo.png", "very-long-file-name-that-should-not-expand-the-entire-preview-window.json" })
                { using var writer = new StreamWriter(zip.CreateEntry(filename).Open()); writer.Write("test"); }
        }
    }
}
finally { Directory.Delete(root, true); }
Console.WriteLine("Preview data, Markdown, sizing, cancellation, PDF ranges and Office regression checks passed.");

sealed class CountedList(double[] values) : IReadOnlyList<double>
{
    public int Reads { get; private set; }
    public int Count => values.Length;
    public double this[int index] { get { Reads++; return values[index]; } }
    public IEnumerator<double> GetEnumerator() => ((IEnumerable<double>)values).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => values.GetEnumerator();
}

namespace WinTools.Services { internal static class ErrorReporter { internal static void Log(string source, Exception ex) { } } }
