using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal sealed class Switch : Client
{
    const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    const int BufferTooSmall = 122;
    static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".chatgpt-switcher", "B");
    static readonly string Home = Path.Combine(Root, "home");
    static readonly string Web = Path.Combine(Root, "web");
    static readonly int Session = Process.GetCurrentProcess().SessionId;

    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    static extern int GetPackagesByPackageFamily(string family, ref int count,
        [Out] IntPtr[] names, ref int size, IntPtr data);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    static extern int GetPackagePathByFullName(string name, ref int size, StringBuilder path);

    internal static string Resolve()
    {
        int count = 0, size = 0;
        if (GetPackagesByPackageFamily(Family, ref count, null, ref size, IntPtr.Zero) != BufferTooSmall)
            throw new InvalidOperationException("未找到当前用户安装的官方 ChatGPT。");
        var names = new IntPtr[count];
        var data = Marshal.AllocHGlobal(checked(size * 2));
        try {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref size, data) != 0)
                throw new IOException();
            for (int i = 0; i < count; i++) {
                string name = Marshal.PtrToStringUni(names[i]);
                int len = 0;
                if (GetPackagePathByFullName(name, ref len, null) != BufferTooSmall) continue;
                var path = new StringBuilder(len);
                if (GetPackagePathByFullName(name, ref len, path) != 0) continue;
                string exe = Path.Combine(path.ToString(), "app", "ChatGPT.exe");
                if (File.Exists(exe)) return exe;
            }
        } finally { Marshal.FreeHGlobal(data); }
        throw new InvalidOperationException("官方应用入口已变更，请检查安装状态。");
    }

    static bool Busy()
    {
        foreach (string name in new [] {"ChatGPT", "codex", "codex-code-mode-host"}) {
            foreach (Process p in Process.GetProcessesByName(name)) using (p) {
                try {
                    if (p.SessionId != Session) continue;
                    if (name == "ChatGPT" || p.MainModule.FileName.IndexOf(
                        @"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                } catch (InvalidOperationException) { if (!p.HasExited) throw; }
                catch (System.ComponentModel.Win32Exception) { if (!p.HasExited) return true; }
            }
        }
        return false;
    }

    internal static void ValidateB(string exe)
    {
        string config = Path.Combine(Home, "config.toml");
        foreach (string path in new [] { Path.GetDirectoryName(Root), Root, Home, Web, config }) {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("B 目录或配置被重定向，已停止启动。");
        }
        string top = Regex.Split(File.ReadAllText(config), @"(?m)^[ \t]*\[")[0];
        if (!Regex.IsMatch(top, "(?m)^[ \t]*cli_auth_credentials_store[ \t]*=[ \t]*\"file\"[ \t]*(?:#[^\r\n]*)?\r?$"))
            throw new InvalidOperationException("B 的独立文件认证设置缺失，已停止启动。");
        // Stop on updates that remove the known profile switches.
        using (var f = File.OpenRead(Path.Combine(Path.GetDirectoryName(exe), "resources", "app.asar"))) {
            byte[] buf = new byte[65536];
            string tail = "";
            bool home = false, web = false;
            int n;
            while ((n = f.Read(buf, 0, buf.Length)) > 0) {
                string part = tail + Encoding.ASCII.GetString(buf, 0, n);
                home |= part.Contains("CODEX_HOME");
                web |= part.Contains("CODEX_ELECTRON_USER_DATA_PATH");
                if (home && web) return;
                tail = part.Substring(Math.Max(0, part.Length - 40));
            }
        }
        throw new InvalidOperationException("当前版本缺少已知的隔离参数，请重新验证后再使用 B。");
    }

    static ProcessStartInfo Plan(string exe, string profile)
    {
        if (profile == "A")
            return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.Windows), "explorer.exe"), @"shell:AppsFolder\" + Family + "!App")
                { UseShellExecute = false };
        ValidateB(exe);
        var info = new ProcessStartInfo(exe, "--user-data-dir=\"" + Web + "\"") {
            UseShellExecute = false, WorkingDirectory = Root
        };
        foreach (string key in Environment.GetEnvironmentVariables().Keys)
            if (Regex.IsMatch(key, "^(CODEX_|OPENAI_|CHATGPT_|ELECTRON_|NODE_OPTIONS$)", RegexOptions.IgnoreCase))
                info.EnvironmentVariables.Remove(key);
        info.EnvironmentVariables["CODEX_HOME"] = Home;
        info.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"] = Web;
        return info;
    }

    internal static string Python() {
        string path = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"python.path")).Trim();
        if (!Path.IsPathRooted(path) || !File.Exists(path))
            throw new InvalidOperationException("找不到 Python，请重新运行 Install.ps1。");
        return path;
    }

    static int Helper(string file, string arguments)
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string python = Python();
        string script = Path.Combine(directory, file);
        var job = new ProcessStartInfo(python, "-I -B \"" + script + "\" " + arguments) {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true
        };
        using (Process p = Process.Start(job)) {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    public override void Sync(string profile)
    {
        if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sync.enabled"))) return;
        if (Helper("projects.py", profile + " --prepare") != 0)
            throw new InvalidOperationException("项目同步未完成。请等其他工具释放文件后重试。");
        RequireIdle();
        int result = Helper("history.py", profile);
        if (result == 22)
            throw new InvalidOperationException("两边都改过同一条对话。两份已保留，未覆盖。");
        if (result != 0)
            throw new InvalidOperationException("对话同步未完成。请检查磁盘空间、数据库占用及版本。");
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    // Win64 INPUT union, compiled /platform:x64.
    [StructLayout(LayoutKind.Explicit, Size=40)]
    struct Input {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public ushort key;
        [FieldOffset(12)] public int flags;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] events, int size);

    static string Identify(string cmd)
    {
        if (String.IsNullOrWhiteSpace(cmd)) return null;
        if (Regex.IsMatch(cmd, @"(?:^|\s)--type=")) return "child";
        if (cmd.Contains("--open-skydive")) return null;
        if (cmd.IndexOf("--user-data-dir", StringComparison.OrdinalIgnoreCase) < 0) return "A";
        Match m = Regex.Match(cmd, "(?:^|\\s)--user-data-dir=(?:\"([^\"]+)\"|(\\S+))",
                              RegexOptions.IgnoreCase);
        return m.Success && String.Equals(m.Groups[1].Value + m.Groups[2].Value, Web,
            StringComparison.OrdinalIgnoreCase) ? "B" : null;
    }

    public override Snapshot Observe()
    {
        if (!Busy()) return new Snapshot();
        string exe = Resolve();
        int pid = 0;
        string profile = null;
        using (var query = new ManagementObjectSearcher("SELECT ProcessId,ExecutablePath,CommandLine " +
            "FROM Win32_Process WHERE Name='ChatGPT.exe' AND SessionId=" + Session))
        using (var rows = query.Get()) {
            foreach (ManagementObject row in rows) using (row) {
                string id = Identify((string)row["CommandLine"]);
                if (id == "child") continue;
                if (!String.Equals((string)row["ExecutablePath"],exe,StringComparison.OrdinalIgnoreCase))
                    return new Snapshot("unknown");
                if (id == null) return new Snapshot("unknown");
                if (pid != 0) return new Snapshot("multiple");
                pid = Convert.ToInt32(row["ProcessId"]);
                profile = id;
            }
        }
        if (pid == 0) return new Snapshot("waiting");
        try {
            using (var p = Process.GetProcessById(pid)) {
                if (!String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))
                    return new Snapshot("unknown");
                return new Snapshot(profile, pid, p.StartTime.ToUniversalTime().Ticks,
                    p.MainWindowHandle != IntPtr.Zero);
            }
        } catch (ArgumentException) { return new Snapshot("waiting"); }
          catch (InvalidOperationException) { return new Snapshot("waiting"); }
    }

    public override bool Occupied() { return Busy(); }

    public override int Activity(Snapshot s)
    {
        long started = (s.Ticks - 621355968000000000L) / 10000000;
        return Helper("activity.py", s.Profile + " " + started);
    }

    public override void Present(Snapshot s, bool quit)
    {
        // Never start a second process just to recover a missing window.
        if (!s.Same(Observe())) throw new InvalidOperationException("客户端状态已变化，请稍后再选。");
        using (var main = Process.GetProcessById(s.Pid)) {
            IntPtr window = main.MainWindowHandle;
            if (window == IntPtr.Zero || !IsWindowEnabled(window) ||
                main.StartTime.ToUniversalTime().Ticks != s.Ticks)
                throw new InvalidOperationException("请从托盘打开原窗口或处理确认框，然后重试。");
            if (IsIconic(window)) ShowWindowAsync(window, 9);
            SetForegroundWindow(window);
            if (!quit) return;
            Thread.Sleep(250);
            if (Activity(s) != 0 || !s.Same(Observe()))
                throw new InvalidOperationException("有任务在运行或窗口已变化，未发送退出指令。");
            Quit(window, main);
        }
    }

    public override void Validate(string id) {
        Plan(Resolve(), id);
        Python();
        string path = AppDomain.CurrentDomain.BaseDirectory;
        foreach (string file in new [] {"activity.py","projects.py","history.py","profiles.py"})
            if (!File.Exists(Path.Combine(path,file))) throw new IOException();
        if (File.Exists(Path.Combine(Path.GetDirectoryName(Root),"history","pending.json")))
            throw new InvalidOperationException("上次同步意外中断。请先检查备份，未启动客户端。");
    }

    public override void Launch(string id)
    {
        var start = Plan(Resolve(),id);
        RequireIdle();
        using (var child = Process.Start(start)) {
            if (child == null) throw new InvalidOperationException("启动请求失败，请检查官方安装。");
        }
    }

    public override void Confirm(string id)
    {
        // A preference write is not a launch failure. The live window takes
        // precedence over this hint the next time the picker opens.
        try { Helper("projects.py", id + " --mark"); }
        catch (Win32Exception) { }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    static void Quit(IntPtr window, Process main)
    {
        var name = new StringBuilder(128);
        int pid;
        GetClassName(window, name, name.Capacity);
        GetWindowThreadProcessId(window, out pid);
        if (main.HasExited || pid != main.Id || name.ToString() != "Chrome_WidgetWin_1" ||
            !IsWindowEnabled(window) || IsIconic(window))
            throw new InvalidOperationException("无法确认官方主窗口，已取消切换。");
        foreach (int key in new [] {16, 17, 18, 81, 91, 92})
            if (GetAsyncKeyState(key) < 0)
                throw new InvalidOperationException("请松开键盘快捷键后重试。");
        var keys = new [] {
            new Input {type=1, key=17}, new Input {type=1, key=81},
            new Input {type=1, key=81, flags=2}, new Input {type=1, key=17, flags=2}
        };
        // One desktop menu accelerator, never confirm any dialog or force termination.
        if (GetForegroundWindow() != window || SendInput(4, keys, Marshal.SizeOf(typeof(Input))) != 4)
            throw new InvalidOperationException("未能向 ChatGPT 发送正常退出请求，请重试。");
    }


    [STAThread]
    static int Main(string[] args)
    {
        string id = args.Length > 0 ? args[0] : "";
        bool diagnostic = args.Length == 2 && (args[1] == "--check" || args[1] == "--probe");
        if (args.Length != 0 && (id != "A" && id != "B" || args.Length != 1 && !diagnostic)) return 2;
        try {
            bool acquired;
            using (var gate = new Mutex(true, @"Local\ChatGPTSwitcher_2p2nqsd0c76g0",out acquired)) {
                if (!acquired) {
                    if (!diagnostic) {
                        foreach (Process p in Process.GetProcessesByName("Switch")) using (p) {
                            if (p.SessionId != Session || p.MainWindowTitle != Picker.Caption ||
                                p.MainModule.FileName != Application.ExecutablePath) continue;
                            if (IsIconic(p.MainWindowHandle)) ShowWindowAsync(p.MainWindowHandle,9);
                            SetForegroundWindow(p.MainWindowHandle);
                        }
                    }
                    return 3;
                }
                try {
                    var client = new Switch();
                    if (diagnostic) {
                        client.Validate(id);
                        if (!Busy()) return 0;
                        if (args[1]=="--check") return 10;
                        Snapshot state = client.Observe();
                        if (!state.IsMain) return 10;
                        if (state.Profile==id) return 13;
                        int code = client.Activity(state);
                        return code==0 ? 12 : code;
                    }
                    new Picker(client,id).ShowDialog();
                    return 0;
                } finally { gate.ReleaseMutex(); }
            }
        } catch (Exception) {
            if (!diagnostic) MessageBox.Show("账号选择器未能正常运行，请检查安装。",Picker.Caption);
            return 1;
        }
    }
}

internal sealed class Snapshot {
    public readonly string Profile;
    public readonly int Pid;
    public readonly long Ticks;
    public readonly bool Visible;
    public Snapshot(string profile="",int pid=0,long ticks=0,bool visible=false) {
        Profile=profile; Pid=pid; Ticks=ticks; Visible=visible;
    }
    public bool IsMain { get { return Profile=="A" || Profile=="B"; } }
    public bool Same(Snapshot other) {
        return IsMain && Profile==other.Profile && Pid==other.Pid && Ticks==other.Ticks && other.Visible;
    }
}

internal abstract class Client {
    public abstract Snapshot Observe();
    public abstract bool Occupied();
    public abstract int Activity(Snapshot s);
    public abstract void Present(Snapshot s, bool quit);
    public abstract void Validate(string id);
    public abstract void Sync(string id);
    public abstract void Launch(string id);
    public abstract void Confirm(string id);
    public virtual void Wait(int delay) { Thread.Sleep(delay); }
    public void RequireIdle() {
        if (Occupied()) throw new InvalidOperationException("检测到客户端再次启动，已停止。请只使用选择器。");
    }

    // One explicit selection, at most one quit request, at most one start request.
    public void Run(string target, Action<string> status) {
        Validate(target);
        status("正在检查当前窗口…");
        Snapshot initial=Observe();
        if (initial.Profile=="multiple")
            throw new InvalidOperationException("已打开多个客户端。请先完全退出多余的窗口，再重试。");
        if (initial.Profile=="unknown")
            throw new InvalidOperationException("无法识别现有客户端。请从官方菜单退出后重试。");
        if (initial.IsMain && initial.Visible) {
            Wait(550);
            Snapshot now=Observe();
            if (initial.Same(now)) {
                if (initial.Profile==target) {
                    Present(now,false);
                    return;
                }
                status("正在检查任务，准备退出当前账号…");
                int result=Activity(now);
                if (result!=0) throw new InvalidOperationException(result==11 ?
                    "还有任务正在运行或排队，已保留当前窗口。请完成后重试。" :
                    "暂时无法确认任务状态。请稍后重试，或从官方菜单退出。");
                Present(now,true);
            } else if (now.IsMain && now.Visible) {
                throw new InvalidOperationException("窗口已变化，未启动新客户端。请重新选择。");
            }
        }
        status(initial.Profile=="" ? "正在确认客户端已退出…" : "等待原进程退出。如在托盘运行，请从托盘选择退出。");
        int quiet=0;
        for (int i=0; i<120 && quiet<8; i++) {
            Wait(250);
            quiet = Occupied() ? 0 : quiet+1;
        }
        if (quiet<8) throw new InvalidOperationException("客户端仍在运行。请检查托盘或退出确认框，然后重试。");
        RequireIdle();
        status("正在准备本地资料…");
        Sync(target);
        RequireIdle();
        status("正在打开 ChatGPT…");
        Launch(target);
        WaitForWindow(target);
        Confirm(target);
    }

    internal void WaitForWindow(string target) {
        Snapshot last=new Snapshot();
        int stable=0;
        for (int i=0; i<70; i++) {
            Wait(500);
            // During activation WMI can report a disappearing child or a temporary main.
            // Only observe here. Never re-launch, focus, or quit an ambiguous process.
            Snapshot now;
            try { now=Observe(); }
            catch (ManagementException) { now=new Snapshot("unknown"); }
            catch (Win32Exception) { now=new Snapshot("unknown"); }
            catch (InvalidOperationException) { now=new Snapshot("unknown"); }
            bool ready=now.Profile==target && now.Visible;
            stable=ready ? (last.Same(now) && last.Visible ? stable+1 : 1) : 0;
            if (stable>=4) return;
            last=now;
        }
        if (last.Profile=="multiple" || (last.IsMain && last.Profile!=target))
            throw new InvalidOperationException("仍有其他客户端窗口，请检查已打开的账号。未重复启动。");
        throw new InvalidOperationException("已发送一次启动请求，尚未确认窗口。请检查托盘，勿重复启动。");
    }
}
