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
    void RememberPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var list = new List<string>(_settings.PathHistory);
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        while (list.Count > 20) list.RemoveAt(list.Count - 1);
        _settings.PathHistory = list;
        PersistSettings();
    }


    string[] GotoSuggestions()
    {
        var list = new List<string>();
        string query = _gotoValue.Peek().Trim();
        var history = _settings.PathHistory;
        if (query.Length == 0)
        {
            foreach (string p in history) { list.Add(p); if (list.Count >= 10) break; }
            if (list.Count == 0)
            {
                list.Add(DirectoryScanner.GetInitialPath());
                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");
                if (Directory.Exists(desk)) list.Add(desk);
            }
            return list.ToArray();
        }
        foreach (string p in history)
            if (p.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                list.Add(p);
                if (list.Count >= 10) break;
            }
        if (Directory.Exists(query))
        {
            // 该方法在渲染期 (@foreach) 调用：Directory.Exists 为真仍可能因权限/junction/断网 UNC 抛
            // UnauthorizedAccessException/IOException，异常冒泡到原生消息循环会崩窗（对比 DirectoryScanner 的 IgnoreInaccessible）。
            try
            {
                foreach (string dir in Directory.GetDirectories(query))
                {
                    list.Add(dir);
                    if (list.Count >= 12) break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // 历史项与枚举项可能因大小写/尾斜杠差异重复，@key="path" 用字符串比较 → 重复键崩渲染。
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return list.Where(p => seen.Add(p)).ToArray();
    }


    void OpenGoto()
    {
        _gotoValue.Value = "";
        _gotoOpen.Value = true;
    }


    void CloseGoto() => _gotoOpen.Value = false;


    void AcceptGoto(string path)
    {
        _gotoOpen.Value = false;
        if (Directory.Exists(path)) { Navigate(path); return; }
        if (File.Exists(path))
        {
            string? parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                Navigate(parent);
                _selected.Value = path;
                _selectedPaths.Update(_ => new HashSet<string>(new[] { path }, StringComparer.OrdinalIgnoreCase));
                return;
            }
        }
        ShowToast("路径不存在：" + path, isError: true);
    }


    void OnGotoKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Enter")
        {
            string path = _gotoValue.Value.Trim();
            // Enter 只接受用户真实输入：目录/文件完整路径交给 AcceptGoto，路径不存在就提示，
            // 绝不静默跳到 suggestions[0]（那是显式点击建议才有的语义）。
            AcceptGoto(path);
            return;
        }
        if (e.Key == "Escape") { CloseGoto(); return; }
    }

    // ---- 预览窗格 ----

}