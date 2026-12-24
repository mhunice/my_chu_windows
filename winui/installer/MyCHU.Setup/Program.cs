using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace MyChu.Setup;

internal static class Program
{
    private const string AppName = "MyCHU";
    private static readonly string AppVersion =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.1";
    private const string Publisher = "mhunice";
    private const string RunKeyPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallKeyPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\MyCHU";
    private const string ExeName = "MyChu.WinUI.exe";

    private static string TargetDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        return args.Any(argument => argument.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            ? Uninstall()
            : Install();
    }

    private static int Install()
    {
        try
        {
            Console.WriteLine($"正在安装 {AppName} {AppVersion} …");
            StopInstalledApplication();
            Directory.CreateDirectory(TargetDir);

            var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
                ?? throw new InvalidOperationException("安装包缺少程序载荷");
            var temporaryZip = Path.Combine(Path.GetTempPath(), $"mychu-install-{Guid.NewGuid():N}.zip");
            using (var file = File.Create(temporaryZip))
            {
                payload.CopyTo(file);
            }
            var extractDir = Path.Combine(Path.GetTempPath(), $"mychu-extract-{Guid.NewGuid():N}");
            try
            {
                ZipFile.ExtractToDirectory(temporaryZip, extractDir);
                var sourceRoot = Directory.Exists(Path.Combine(extractDir, AppName))
                    ? Path.Combine(extractDir, AppName)
                    : extractDir;
                CopyDirectory(sourceRoot, TargetDir);
            }
            finally
            {
                TryDelete(temporaryZip);
                TryDeleteDirectory(extractDir);
            }

            var executable = Path.Combine(TargetDir, ExeName);
            if (!File.Exists(executable))
            {
                Console.Error.WriteLine("安装失败：未找到程序文件。");
                return 1;
            }

            WriteShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MyCHU.lnk"), executable);
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desktop))
            {
                WriteShortcut(Path.Combine(desktop, "MyCHU.lnk"), executable);
            }
            WriteUninstallScript(executable);
            RegisterUninstall(executable);

            Console.WriteLine($"已安装到 {TargetDir}");
            Console.WriteLine("已创建开始菜单与桌面快捷方式；可在“设置 → 应用 → 已安装的应用”中卸载。");
            Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = TargetDir, UseShellExecute = true });
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("安装失败：" + error.Message);
            return 1;
        }
    }

    private static void StopInstalledApplication()
    {
        var expectedExecutable = Path.GetFullPath(Path.Combine(TargetDir, ExeName));
        foreach (var process in Process.GetProcessesByName("MyChu.WinUI"))
        {
            using (process)
            {
                if (process.HasExited) continue;
                // Only stop the application being upgraded, not portable builds or
                // another account's app. Never read or modify their data directories.
                var executable = process.MainModule?.FileName;
                if (executable is null || !string.Equals(Path.GetFullPath(executable),
                        expectedExecutable, StringComparison.OrdinalIgnoreCase)) continue;
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(15000))
                    throw new IOException("旧版 MyCHU 尚未退出，请在托盘中退出后再安装。");
            }
        }
    }

    private static int Uninstall()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("MyChu.WinUI"))
            {
                try { process.Kill(); } catch { }
            }
            Thread.Sleep(500);
            RunReg("delete", RunKeyPath, "/v", "MyCHU", "/f");
            RunReg("delete", UninstallKeyPath, "/f");
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MyCHU.lnk"));
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desktop))
            {
                TryDelete(Path.Combine(desktop, "MyCHU.lnk"));
            }
            if (Directory.Exists(TargetDir))
            {
                Directory.Delete(TargetDir, true);
            }
            Console.WriteLine("已卸载 MyCHU（用户数据保留在 %LOCALAPPDATA%\\MYCHU）。");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("卸载失败：" + error.Message);
            return 1;
        }
    }

    private static void WriteUninstallScript(string executable)
    {
        var script = $"""
$ErrorActionPreference = 'SilentlyContinue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
Get-Process 'MyChu.WinUI' | Stop-Process -Force
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'MyCHU'
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MyCHU' -Recurse
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'MyCHU.lnk')
Remove-Item (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'MyCHU.lnk')
Start-Process 'cmd.exe' -ArgumentList '/c ping -n 2 127.0.0.1 >nul & rmdir /s /q "{TargetDir}"' -WindowStyle Hidden
""";
        File.WriteAllText(Path.Combine(TargetDir, "uninstall.ps1"), script, new UTF8Encoding(false));
    }

    private static void RegisterUninstall(string executable)
    {
        RunReg("add", UninstallKeyPath, "/v", "DisplayName", "/d", AppName, "/f");
        RunReg("add", UninstallKeyPath, "/v", "DisplayVersion", "/d", AppVersion, "/f");
        RunReg("add", UninstallKeyPath, "/v", "Publisher", "/d", Publisher, "/f");
        RunReg("add", UninstallKeyPath, "/v", "InstallLocation", "/d", TargetDir, "/f");
        RunReg("add", UninstallKeyPath, "/v", "DisplayIcon", "/d", executable + ",0", "/f");
        var uninstall = $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(TargetDir, "uninstall.ps1")}\"";
        RunReg("add", UninstallKeyPath, "/v", "UninstallString", "/d", uninstall, "/f");
    }

    private static void RunReg(params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo("reg.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            process?.WaitForExit(10000);
        }
        catch
        {
        }
    }

    private static void WriteShortcut(string path, string target)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = TargetDir;
            shortcut.Description = "长安大学第三方校园助手（WinUI 3 原生客户端）";
            shortcut.IconLocation = target + ",0";
            shortcut.Save();
            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
        catch
        {
            // 快捷方式失败不影响主程序安装。
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }
}
