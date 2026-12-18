using System.Collections.Generic;

namespace AwAUI.Files.Core.Models;

/// <summary>
/// 一个标签页自己的路径与导航历史，切换标签互不干扰。
/// </summary>
public sealed class FileTab
{
    private readonly List<string> _history = new();
    private int _index = -1;

    public string Id { get; }
    public bool IsHome { get; set; }
    public bool IsSettings { get; set; }

    /// <summary>固定标签：置顶且关闭按钮隐藏（需先取消固定），避免误关重要目录。</summary>
    public bool IsPinned { get; set; }

    /// <summary>用户重命名的显示标题（空=用路径末段），仅影响显示不改路径。</summary>
    public string CustomTitle { get; set; } = "";
    public IReadOnlyList<string> History => _history;
    public int HistoryIndex => _index;
    public bool CanBack => _index > 0;
    public bool CanForward => _index >= 0 && _index < _history.Count - 1;

    public string Path => _index >= 0 && _index < _history.Count ? _history[_index] : string.Empty;

    public string Title
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CustomTitle)) return CustomTitle;
            if (IsSettings) return "设置";
            if (IsHome) return "主页";
            string path = Path;
            if (string.IsNullOrEmpty(path)) return "新标签";
            string name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(name) ? path : name;
        }
    }

    public FileTab(string id, string path, bool isHome = false, bool isSettings = false)
    {
        Id = id;
        if (!string.IsNullOrEmpty(path)) Navigate(path);
        IsHome = isHome;
        IsSettings = isSettings;
    }

    public void Navigate(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (Path == path) return;
        if (_index < _history.Count - 1) _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add(path);
        _index = _history.Count - 1;
        IsHome = false;
        IsSettings = false;
    }

    /// <summary>
    /// 后退一格。移动到真实历史路径时必须清掉主页/设置标志：OpenHome/CloseTab「转到主页」
    /// 只置 IsHome=true 而不改历史，若后退仍保留该标志，_page 停在 home 而 _path 变成真实目录，
    /// 出现"主页页下后台扫目录"的持久错配。
    /// </summary>
    public string? Back()
    {
        if (!CanBack) return null;
        _index--;
        IsHome = false;
        IsSettings = false;
        return Path;
    }

    public string? Forward()
    {
        if (!CanForward) return null;
        _index++;
        IsHome = false;
        IsSettings = false;
        return Path;
    }
}
