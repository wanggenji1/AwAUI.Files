using AwAUI.Svg;

namespace AwAUI.Files.UI;

/// <summary>
/// 界面语义图标：AwAUI.Icons.Lucide 0.2.19 只收录 34 个图标，
/// 这里按同一 24×24 / currentColor 描边风格自绘缺失图标，
/// 避免"剪切用省略号、粘贴用文件夹"这类借名错配。
/// </summary>
public static class UiIcons
{
    static readonly SvgParseOptions Options = new()
    {
        MaxInputLength = 16 * 1024,
        MaxDepth = 16,
    };

    const string Head = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\">";

    static SvgDocument Parse(string body) => SvgDocument.Parse(Head + body + "</svg>", Options);

    // ---- 文件操作 ----
    public static SvgDocument Scissors { get; } = Parse("<circle cx=\"6\" cy=\"6\" r=\"2.6\"/><circle cx=\"6\" cy=\"18\" r=\"2.6\"/><path d=\"M8.3 7.6 20 19M8.3 16.4 20 5\"/>");
    public static SvgDocument ClipboardPaste { get; } = Parse("<rect x=\"5\" y=\"4\" width=\"14\" height=\"17\" rx=\"2\"/><path d=\"M9 4h6v3H9z\"/><path d=\"M12 11v5M9.5 13.5 12 16l2.5-2.5\"/>");
    public static SvgDocument Pencil { get; } = Parse("<path d=\"M4 20l1-4L16 5l3 3L8 19z\"/><path d=\"M14 7l3 3\"/>");
    public static SvgDocument Trash { get; } = Parse("<path d=\"M4 7h16\"/><path d=\"M9 7V4h6v3\"/><path d=\"M6 7l1 13h10l1-13\"/><path d=\"M10 11v6M14 11v6\"/>");
    public static SvgDocument FilePlus { get; } = Parse("<path d=\"M6 3h8l4 4v14H6z\"/><path d=\"M14 3v4h4\"/><path d=\"M12 11v6M9 14h6\"/>");
    public static SvgDocument FolderPlus { get; } = Parse("<path d=\"M3 7a1.5 1.5 0 0 1 1.5-1.5h4l2 2h9A1.5 1.5 0 0 1 21 9v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18z\"/><path d=\"M12 11v6M9 14h6\"/>");
    public static SvgDocument FolderOpen { get; } = Parse("<path d=\"M3 7a1.5 1.5 0 0 1 1.5-1.5h4l2 2h8A1.5 1.5 0 0 1 20 9v1\"/><path d=\"M3 18l2.2-8h15.3l-2.2 8z\"/>");
    public static SvgDocument ExternalLink { get; } = Parse("<path d=\"M14 4h6v6\"/><path d=\"M20 4l-9 9\"/><path d=\"M18 13v5a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h5\"/>");
    public static SvgDocument Archive { get; } = Parse("<rect x=\"3\" y=\"4\" width=\"18\" height=\"4\" rx=\"1\"/><path d=\"M5 8v11a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8\"/><path d=\"M10 12h4\"/>");
    public static SvgDocument Star { get; } = Parse("<path d=\"M12 3.5l2.6 5.4 5.9.8-4.3 4.1 1.1 5.9L12 16.9 6.7 19.7l1.1-5.9L3.5 9.7l5.9-.8z\"/>");
    public static SvgDocument Eye { get; } = Parse("<path d=\"M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z\"/><circle cx=\"12\" cy=\"12\" r=\"2.8\"/>");
    public static SvgDocument EyeOff { get; } = Parse("<path d=\"M3 3l18 18\"/><path d=\"M10.6 6A9.9 9.9 0 0 1 12 5.5c6 0 9.5 6.5 9.5 6.5a17 17 0 0 1-3.2 3.9\"/><path d=\"M6.5 7.7A16.7 16.7 0 0 0 2.5 12S6 18.5 12 18.5c1.4 0 2.7-.3 3.9-.8\"/>");

    // ---- 导航 / 历史 ----
    public static SvgDocument Undo { get; } = Parse("<path d=\"M4 9h10a5 5 0 0 1 0 10h-4\"/><path d=\"M8 5L4 9l4 4\"/>");
    public static SvgDocument Redo { get; } = Parse("<path d=\"M20 9H10a5 5 0 0 0 0 10h4\"/><path d=\"M16 5l4 4-4 4\"/>");
    public static SvgDocument ArrowUp { get; } = Parse("<path d=\"M12 19V5\"/><path d=\"M6 11l6-6 6 6\"/>");

    // ---- 窗口 / 设置分类 ----
    public static SvgDocument WindowMax { get; } = Parse("<rect x=\"4\" y=\"4\" width=\"16\" height=\"16\" rx=\"2\"/>");
    public static SvgDocument Sliders { get; } = Parse("<path d=\"M4 7h10M18 7h2M4 17h2M10 17h10\"/><circle cx=\"16\" cy=\"7\" r=\"2\"/><circle cx=\"8\" cy=\"17\" r=\"2\"/>");
    public static SvgDocument Palette { get; } = Parse("<circle cx=\"12\" cy=\"12\" r=\"9\"/><circle cx=\"8\" cy=\"10\" r=\"1\"/><circle cx=\"12\" cy=\"7.5\" r=\"1\"/><circle cx=\"16\" cy=\"10\" r=\"1\"/><circle cx=\"14.5\" cy=\"15\" r=\"1\"/>");
    public static SvgDocument Layout { get; } = Parse("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M3 9h18M9 9v11\"/>");
    public static SvgDocument Tabs { get; } = Parse("<rect x=\"3\" y=\"7\" width=\"18\" height=\"13\" rx=\"2\"/><path d=\"M3 7l3-3h6v3M12 4h4l2 3\"/>");
    public static SvgDocument Sidebar { get; } = Parse("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M9 4v16\"/>");
    public static SvgDocument Menu { get; } = Parse("<path d=\"M4 6h16M4 12h16M4 18h16\"/>");
    public static SvgDocument Keyboard { get; } = Parse("<rect x=\"2.5\" y=\"6\" width=\"19\" height=\"12\" rx=\"2\"/><path d=\"M6 10h.01M9 10h.01M12 10h.01M15 10h.01M18 10h.01M7 14h10\"/>");
    public static SvgDocument Plug { get; } = Parse("<path d=\"M9 3v5M15 3v5\"/><path d=\"M6 8h12v3a6 6 0 0 1-12 0z\"/><path d=\"M12 17v4\"/>");
    public static SvgDocument Tag { get; } = Parse("<path d=\"M3 12V4h8l10 10-8 8z\"/><circle cx=\"7.5\" cy=\"7.5\" r=\"1.4\"/>");
}
