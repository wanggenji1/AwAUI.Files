using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.UI;
using AwAUI.Controls;
using AwAUI.Controls.Primitives;
using AwAUI.Platform;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using AwAUI.Themes.Fluent;

namespace AwAUI.Files.UI;

public partial class App
{
    void TagSelected()
    {
        FileEntry? entry = FindSelected();
        if (entry is null) { ShowToast("请先选择一个项目", isError: true); return; }
        _tagTargetPath = entry.FullPath;
        _tagInput.Value = "";
        _tagModalOpen.Value = true;
    }


    void AddTagToTarget()
    {
        string tag = _tagInput.Value?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(_tagTargetPath) || tag.Length == 0) return;
        TagService.AddTag(_settings, _tagTargetPath!, tag);
        PersistSettings();
        _tagInput.Value = "";
        _status.Value = "已添加标签：" + tag;
        Refresh();
    }


    void RemoveTagFromTarget(string tag)
    {
        if (string.IsNullOrWhiteSpace(_tagTargetPath)) return;
        TagService.RemoveTag(_settings, _tagTargetPath!, tag);
        PersistSettings();
        _status.Value = "已移除标签：" + tag;
        Refresh();
    }


    void CloseTagModal() => _tagModalOpen.Value = false;


    string[] AllTags() => TagService.AllTags(_settings);


    void SetTagFilter(string tag)
    {
        _tagFilter.Value = string.Equals(_tagFilter.Peek(), tag, StringComparison.OrdinalIgnoreCase) ? "" : tag;
        Refresh();
    }

    // ---- 标签页固定 / 重命名 ----

}