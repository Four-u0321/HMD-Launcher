using System.Net;
using System.Windows.Forms;

namespace HMDLauncher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Windows 7 默认不会启用 TLS 1.2，先打开以保证 LittleSkin / GitHub / 镜像站 HTTPS 可用。
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        try { Application.SetHighDpiMode(HighDpiMode.SystemAware); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        UiScale.Initialize();
        Application.ThreadException += (_, e) =>
        {
            MessageBox.Show(
                "启动器发生了未处理的错误：\n" + e.Exception.Message +
                "\n\n可以重试；如果问题持续，请查看配置目录并反馈日志。",
                "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.Run(new MainForm());
    }
}
