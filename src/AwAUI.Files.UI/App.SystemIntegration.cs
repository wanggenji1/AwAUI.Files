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
    bool _pendingWinEEnable;


    void ApplySystemIntegration(string key, bool value)
    {
        try
        {
            switch (key)
            {
                case "StartWithWindows":
                    ReportIntegration(SystemIntegration.SetStartWithWindows(value, new SystemIntegration.RegistryWriter()));
                    break;
                case "IntegrateWithShell":
                    ReportIntegration(SystemIntegration.SetShellIntegration(value, new SystemIntegration.RegistryWriter()));
                    break;
                case "StartMenuEntry":
                    ReportIntegration(SystemIntegration.SetStartMenuEntry(value, new SystemIntegration.StartMenuWriter()));
                    break;
                case "ReplaceWinE":
                    _pendingWinEEnable = value;
                    if (value)
                    {
                        OpenConfirm("replaceWinE", "接管 Win+E",
                            "将修改系统文件夹的打开方式关联到本程序，影响其它用户程序。本程序关闭该开关时会自动还原原关联。确定继续吗？",
                            "确定接管", Array.Empty<string>());
                    }
                    else ExecuteReplaceWinE(false);
                    break;
            }
        }
        catch (Exception e)
        {
            ShowToast("系统集成设置失败：" + e.Message, isError: true);
        }
    }


    void ReportIntegration(SystemIntegration.OperationResult result) => ShowToast(result.Message, isError: !result.Success);


    void ExecuteReplaceWinE(bool enable)
    {
        SystemIntegration.OperationResult result = SystemIntegration.SetReplaceWinE(enable, new SystemIntegration.RegistryWriter());
        ReportIntegration(result);
        if (!result.Success) _settings.ReplaceWinE = !enable; // 失败回退开关状态，避免"显示已接管但实际未生效"
    }

    // ---- 图标尺寸档位 ----

    int GridIconSize => GetSettingText("IconSize", "中") switch

    {
        "小" => 28,
        "大" => 56,
        "超大" => 76,
        _ => 40,
    };

    // ---- 文件标签 ----

}