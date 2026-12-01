// =============================================================================
//  AnyDesk PassTyper 2.0  -  Enterprise edition
//  Developed by Marwen Mahmoud - https://github.com/exentis-tech/AnydeskPassTyper
//  Types stored admin credentials into an AnyDesk remote session as real
//  keystrokes (works on UAC / secure desktop / logon screen, no clipboard).
//
//  Source is C# 5 compatible so it builds with the compiler that ships with
//  Windows (.NET Framework 4.x csc.exe) - see build.cmd.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AnyDesk PassTyper")]
[assembly: AssemblyDescription("Types stored admin credentials into AnyDesk remote sessions")]
[assembly: AssemblyProduct("AnyDesk PassTyper")]
[assembly: AssemblyCompany("Marwen Mahmoud")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Marwen Mahmoud")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace PassTyper
{
    // ------------------------------------------------------------------ Win32
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion U; }

    static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern short VkKeyScanEx(char ch, IntPtr hkl);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnloadKeyboardLayout(IntPtr hkl);
        [DllImport("user32.dll")] public static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[] list);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    }

    // ----------------------------------------------------------------- Program
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "Local\\AnyDeskPassTyper.v2", out created))
            {
                if (!created)
                {
                    MessageBox.Show("AnyDesk PassTyper is already running.\nLook for the key icon in the system tray.",
                        "AnyDesk PassTyper", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show("Unexpected error: " + e.Exception.Message, "AnyDesk PassTyper",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.Run(new TrayApp());
            }
        }
    }

    // ------------------------------------------------------------------- Data
    [DataContract]
    public class Profile
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string Username;
        [DataMember] public string Secret;   // DPAPI-protected password, base64
        [DataMember] public string Notes;
        [DataMember] public string Updated;
    }

    [DataContract]
    public class ProfileFile
    {
        [DataMember] public int Version = 2;
        [DataMember] public List<Profile> Profiles = new List<Profile>();
    }

    [DataContract]
    public class Settings
    {
        [DataMember] public string Mode = "Layout";     // Layout | Unicode
        [DataMember] public string Layout = "";         // "" = auto (technician keyboard)
        [DataMember] public int DelayMs = 25;
                [DataMember] public bool ShowBar = true;
        [DataMember] public int BarX = int.MinValue;
        [DataMember] public int BarY = int.MinValue;

        public void Normalize()
        {
            if (Mode != "Unicode") Mode = "Layout";
            if (Layout == null) Layout = "";
            if (DelayMs < 1 || DelayMs > 1000) DelayMs = 25;
        }
    }

    // ------------------------------------------------- Central policy (HKLM)
    //  HKLM\SOFTWARE\Policies\AnyDeskPassTyper
    //    AllowedProcesses  REG_SZ / REG_MULTI_SZ  e.g. "anydesk;MyCustomClient"
    //    ForceMode         REG_SZ   Layout | Unicode
    //    ForceLayout       REG_SZ   "" (auto) or KLID e.g. 0000040C
    //    MinDelayMs        REG_DWORD
    //    AuditLog          REG_DWORD 1 (default) / 0
    static class Policy
    {
        public const string KeyPath = @"SOFTWARE\Policies\AnyDeskPassTyper";
        public static string[] AllowedProcesses = new[] { "anydesk" };
        public static bool AllowedFromPolicy;
        public static string ForceMode;
        public static string ForceLayout;
        public static int MinDelayMs;
        public static bool Audit = true;

        public static void Load()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(KeyPath))
                {
                    if (k == null) return;
                    object v = k.GetValue("AllowedProcesses");
                    string[] list = null;
                    if (v is string[]) list = (string[])v;
                    else if (v is string) list = ((string)v).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
                    if (list != null)
                    {
                        list = list.Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        if (list.Length > 0) { AllowedProcesses = list; AllowedFromPolicy = true; }
                    }
                    string fm = k.GetValue("ForceMode") as string;
                    if (fm == "Layout" || fm == "Unicode") ForceMode = fm;
                    ForceLayout = k.GetValue("ForceLayout") as string;
                    object d = k.GetValue("MinDelayMs");
                    if (d is int) MinDelayMs = (int)d;
                    object a = k.GetValue("AuditLog");
                    if (a is int) Audit = (int)a != 0;
                }
            }
            catch { }
        }

        public static bool IsAllowed(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            foreach (string s in AllowedProcesses)
                if (processName.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static string EffectiveMode { get { return ForceMode ?? Store.Settings.Mode; } }
        public static string EffectiveLayout { get { return ForceLayout ?? Store.Settings.Layout; } }
        public static int EffectiveDelay { get { return Math.Max(Store.Settings.DelayMs, MinDelayMs); } }
    }

    // ----------------------------------------------------------------- Store
    static class Store
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnyDeskPassTyper");
        static string ProfilesPath { get { return Path.Combine(Dir, "profiles.dat"); } }
        static string SettingsPath { get { return Path.Combine(Dir, "settings.json"); } }
        public static string AuditPath { get { return Path.Combine(Dir, "audit.log"); } }
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AnyDeskPassTyper.v2/DPAPI");

        public static List<Profile> Profiles = new List<Profile>();
        public static Settings Settings = new Settings();

        /// <returns>true on first run</returns>
        public static bool Load()
        {
            Directory.CreateDirectory(Dir);
            bool first = !File.Exists(SettingsPath);
            try { if (!first) Settings = FromJson<Settings>(File.ReadAllBytes(SettingsPath)); }
            catch { Settings = null; }
            if (Settings == null) Settings = new Settings();
            Settings.Normalize();

            if (File.Exists(ProfilesPath))
            {
                try
                {
                    byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(ProfilesPath), Entropy, DataProtectionScope.CurrentUser);
                    ProfileFile pf = FromJson<ProfileFile>(raw);
                    Array.Clear(raw, 0, raw.Length);
                    Profiles = (pf != null && pf.Profiles != null) ? pf.Profiles : new List<Profile>();
                }
                catch (Exception ex)
                {
                    string bad = ProfilesPath + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".unreadable";
                    try { File.Move(ProfilesPath, bad); } catch { }
                    MessageBox.Show("Saved profiles could not be decrypted (" + ex.Message + ").\n" +
                        "They were created by another Windows account or PC. The file was moved to:\n" + bad,
                        "AnyDesk PassTyper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Profiles = new List<Profile>();
                }
            }
            return first;
        }

        public static void SaveProfiles()
        {
            var pf = new ProfileFile { Profiles = Profiles };
            byte[] raw = ToJson(pf);
            byte[] enc = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
            Array.Clear(raw, 0, raw.Length);
            WriteAtomic(ProfilesPath, enc);
        }

        public static void SaveSettings() { WriteAtomic(SettingsPath, ToJson(Settings)); }

        public static string ProtectPassword(char[] pw)
        {
            byte[] b = Encoding.Unicode.GetBytes(pw);
            try { return Convert.ToBase64String(ProtectedData.Protect(b, Entropy, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(b, 0, b.Length); }
        }

        public static char[] UnprotectPassword(string secret)
        {
            byte[] b = ProtectedData.Unprotect(Convert.FromBase64String(secret), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.Unicode.GetChars(b); }
            finally { Array.Clear(b, 0, b.Length); }
        }

        /// <summary>The single stored credential (null if none yet).</summary>
        public static Profile Credential
        {
            get { return Profiles.Count > 0 ? Profiles[0] : null; }
        }

        public static void Audit(string line)
        {
            if (!Policy.Audit) return;
            try
            {
                var fi = new FileInfo(AuditPath);
                if (fi.Exists && fi.Length > 1024 * 1024) { File.Copy(AuditPath, AuditPath + ".1", true); File.Delete(AuditPath); }
                File.AppendAllText(AuditPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    Environment.UserName + "  " + line + Environment.NewLine);
            }
            catch { }
        }

        static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch (Exception) { File.Copy(tmp, path, true); File.Delete(tmp); }   // e.g. redirected AppData on a share
        }

        static byte[] ToJson<T>(T o)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream()) { ser.WriteObject(ms, o); return ms.ToArray(); }
        }

        static T FromJson<T>(byte[] b)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(b)) return (T)ser.ReadObject(ms);
        }
    }

    // --------------------------------------------------------------- Autostart
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "AnyDeskPassTyper";

        public static bool Enabled
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(Name) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(Name, false);
                }
            }
        }
    }

    // -------------------------------------------------------------- Keyboards
    static class Layouts
    {
        public static readonly KeyValuePair<string, string>[] List = new[]
        {
            new KeyValuePair<string,string>("",         "Auto - same as my keyboard (AnyDesk Translate mode)"),
            new KeyValuePair<string,string>("0000040C", "French (France) AZERTY"),
            new KeyValuePair<string,string>("0000080C", "French (Belgium) AZERTY"),
            new KeyValuePair<string,string>("0000100C", "French (Switzerland)"),
            new KeyValuePair<string,string>("00001009", "French (Canada)"),
            new KeyValuePair<string,string>("00000409", "English (US) QWERTY"),
            new KeyValuePair<string,string>("00020409", "English (US-International)"),
            new KeyValuePair<string,string>("00000809", "English (UK)"),
            new KeyValuePair<string,string>("00000407", "German QWERTZ"),
            new KeyValuePair<string,string>("00000807", "German (Switzerland)"),
            new KeyValuePair<string,string>("0000040A", "Spanish"),
            new KeyValuePair<string,string>("0000080A", "Spanish (Latin America)"),
            new KeyValuePair<string,string>("00000410", "Italian"),
            new KeyValuePair<string,string>("00000816", "Portuguese"),
            new KeyValuePair<string,string>("00000413", "Dutch"),
        };

        public static string NameOf(string klid)
        {
            foreach (var kv in List) if (string.Equals(kv.Key, klid ?? "", StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return klid;
        }
    }

    // ------------------------------------------------------------------ Typer
    struct Step { public ushort Code; public bool Up; public bool Ext; public bool Uni; }

    static class Typer
    {
        const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4, KEYEVENTF_SCANCODE = 0x8;
        const ushort SC_LSHIFT = 0x2A, SC_LCTRL = 0x1D, SC_ALT = 0x38, SC_SPACE = 0x39, SC_TAB = 0x0F;

        public static IntPtr LastWindow = IntPtr.Zero;
        public static string LastTitle = "";
        public static string LastProcess = "";
        static readonly uint MyPid = (uint)Process.GetCurrentProcess().Id;
        static readonly string[] IgnoredClasses = {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "Progman", "WorkerW" };

        /// <summary>Remembers the last foreground window that is not ours / not the taskbar.</summary>
        public static bool TrackForeground()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero || h == LastWindow) return false;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid == MyPid) return false;
            var sb = new StringBuilder(256); Native.GetClassName(h, sb, 256);
            if (Array.IndexOf(IgnoredClasses, sb.ToString()) >= 0) return false;
            LastWindow = h;
            var t = new StringBuilder(256); Native.GetWindowText(h, t, 256);
            LastTitle = t.ToString();
            LastProcess = ProcessNameOf(h);
            return true;
        }

        public static string ProcessNameOf(IntPtr h)
        {
            try { uint pid; Native.GetWindowThreadProcessId(h, out pid); return Process.GetProcessById((int)pid).ProcessName; }
            catch { return ""; }
        }

        public static bool CapsLockOn() { return (Native.GetKeyState(0x14) & 1) != 0; }

        static bool WaitModifiersReleased(int timeoutMs)
        {
            int[] vks = { 0x10, 0x11, 0x12, 0x5B, 0x5C };
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                bool any = false;
                foreach (int v in vks) if ((Native.GetAsyncKeyState(v) & 0x8000) != 0) { any = true; break; }
                if (!any) return true;
                Thread.Sleep(30);
            }
            return false;
        }

        static void Tap(List<Step> p, ushort sc)
        {
            p.Add(new Step { Code = sc });
            p.Add(new Step { Code = sc, Up = true });
        }

        // Never puts password characters into messages.
        static string Plan(List<Step> p, char c, int pos, bool unicode, IntPtr hkl)
        {
            if (unicode)
            {
                p.Add(new Step { Code = c, Uni = true });
                p.Add(new Step { Code = c, Uni = true, Up = true });
                return null;
            }
            short r = Native.VkKeyScanEx(c, hkl);
            if (r == -1) return "character #" + pos + " does not exist on the target keyboard layout.";
            uint vk = (uint)(r & 0xFF);
            int sh = (r >> 8) & 0xFF;
            bool shift = (sh & 1) != 0, ctrl = (sh & 2) != 0, alt = (sh & 4) != 0;
            if ((sh & ~7) != 0 || ctrl != alt) return "character #" + pos + " needs an unsupported key combination on this layout.";
            ushort sc = (ushort)Native.MapVirtualKeyEx(vk, 0, hkl);      // MAPVK_VK_TO_VSC
            if (sc == 0) return "character #" + pos + " has no key on this layout.";
            bool dead = (Native.MapVirtualKeyEx(vk, 2, hkl) & 0x80000000) != 0; // MAPVK_VK_TO_CHAR
            bool altgr = ctrl && alt;

            if (shift) p.Add(new Step { Code = SC_LSHIFT });
            if (altgr) { p.Add(new Step { Code = SC_LCTRL }); p.Add(new Step { Code = SC_ALT, Ext = true }); }
            Tap(p, sc);
            if (altgr) { p.Add(new Step { Code = SC_ALT, Ext = true, Up = true }); p.Add(new Step { Code = SC_LCTRL, Up = true }); }
            if (shift) p.Add(new Step { Code = SC_LSHIFT, Up = true });
            if (dead) Tap(p, SC_SPACE);    // dead key (^ ¨ ` ~ ') + space = the character itself
            return null;
        }

        static void Send(Step s, int delay)
        {
            var inp = new INPUT[1];
            inp[0].type = 1;
            inp[0].U.ki.wVk = 0;
            inp[0].U.ki.wScan = s.Code;
            inp[0].U.ki.dwFlags = s.Uni
                ? KEYEVENTF_UNICODE | (s.Up ? KEYEVENTF_KEYUP : 0)
                : KEYEVENTF_SCANCODE | (s.Up ? KEYEVENTF_KEYUP : 0) | (s.Ext ? KEYEVENTF_EXTENDEDKEY : 0);
            Native.SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(delay);
        }

        static void ReleaseModifiers()
        {
            Send(new Step { Code = SC_LSHIFT, Up = true }, 1);
            Send(new Step { Code = SC_LCTRL, Up = true }, 1);
            Send(new Step { Code = SC_ALT, Ext = true, Up = true }, 1);
        }

        /// <returns>null on success, otherwise an error message. Nothing is typed if validation fails.</returns>
        public static string Run(IntPtr target, string user, char[] pw, bool unicode, string klid, int delayMs, bool refocus)
        {
            if (target == IntPtr.Zero || !Native.IsWindow(target)) return "No AnyDesk session window. Click into the session first.";

            IntPtr hkl = IntPtr.Zero;
            bool loadedByUs = false;
            if (!unicode)
            {
                if (string.IsNullOrEmpty(klid))
                {
                    uint pid;
                    hkl = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(target, out pid));
                }
                else
                {
                    int n = Native.GetKeyboardLayoutList(0, null);
                    var before = new IntPtr[Math.Max(n, 1)];
                    Native.GetKeyboardLayoutList(before.Length, before);
                    hkl = Native.LoadKeyboardLayout(klid, 0x80);           // KLF_NOTELLSHELL
                    if (hkl == IntPtr.Zero) return "Keyboard layout " + klid + " could not be loaded.";
                    loadedByUs = Array.IndexOf(before, hkl) < 0;
                }
            }

            var plan = new List<Step>();
            try
            {
                if (!string.IsNullOrEmpty(user))
                {
                    for (int i = 0; i < user.Length; i++)
                    {
                        string e = Plan(plan, user[i], i + 1, unicode, hkl);
                        if (e != null) return "Username: " + e;
                    }
                    Tap(plan, SC_TAB);
                }
                for (int i = 0; i < pw.Length; i++)
                {
                    string e = Plan(plan, pw[i], i + 1, unicode, hkl);
                    if (e != null) return "Password: " + e + " Nothing was typed.";
                }

                if (refocus && Native.GetForegroundWindow() != target)
                {
                    Native.SetForegroundWindow(target);
                    Thread.Sleep(300);
                }
                if (!WaitModifiersReleased(5000)) return "Release Ctrl / Alt / Shift / Win and try again.";
                Thread.Sleep(80);
                if (Native.GetForegroundWindow() != target)
                    return "The AnyDesk window could not be brought to the front. Click into the session and retry. Nothing was typed.";

                foreach (Step s in plan)
                {
                    if (Native.GetForegroundWindow() != target)
                    {
                        ReleaseModifiers();
                        return "Focus left the AnyDesk window while typing - stopped. Clear the field and retry.";
                    }
                    Send(s, delayMs);
                }
                return null;
            }
            finally
            {
                for (int i = 0; i < plan.Count; i++) plan[i] = new Step();
                plan.Clear();
                if (loadedByUs && hkl != IntPtr.Zero) Native.UnloadKeyboardLayout(hkl);
            }
        }
    }

    // ---------------------------------------------------------------- Hotkeys
    public delegate void HotkeyHandler(int id);

    class HotkeyWindow : NativeWindow, IDisposable
    {
        public event HotkeyHandler Pressed;
        readonly List<int> ids = new List<int>();

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public bool Add(int id, uint mod, uint vk)
        {
            bool ok = Native.RegisterHotKey(Handle, id, mod | 0x4000, vk);  // MOD_NOREPEAT
            if (ok) ids.Add(id);
            return ok;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (int id in ids) Native.UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }

    // --------------------------------------------------------------------- UI
    static class Ui
    {
        static float scale;
        public static readonly Font Font = new Font("Segoe UI", 9f);
        public static readonly Font Bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        public static readonly Color Accent = Color.FromArgb(0, 99, 177);

        public static int S(int px)
        {
            if (scale == 0) using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            return (int)Math.Round(px * scale);
        }

        public static void Dialog(Form f, string title)
        {
            f.Text = title;
            f.Font = Font;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.MaximizeBox = false; f.MinimizeBox = false;
            f.TopMost = true;
            f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.Padding = new Padding(S(12));
            f.Icon = AppIcon.Large;
        }

        public static FlowLayoutPanel Root(Form f)
        {
            var root = new FlowLayoutPanel();
            root.FlowDirection = FlowDirection.TopDown; root.WrapContents = false;
            root.AutoSize = true; root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            root.Location = new Point(S(12), S(12));
            f.Controls.Add(root);
            return root;
        }

        public static TableLayoutPanel Table()
        {
            var t = new TableLayoutPanel();
            t.ColumnCount = 2; t.AutoSize = true; t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
            return t;
        }

        public static T Row<T>(TableLayoutPanel t, string label, T c) where T : Control
        {
            var l = new Label(); l.Text = label; l.AutoSize = true; l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, S(6), S(12), S(6));
            t.Controls.Add(l);
            c.Margin = new Padding(0, S(3), 0, S(3));
            t.Controls.Add(c);
            return c;
        }

        public static void Span(TableLayoutPanel t, Control c)
        {
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
        }

        public static Label Note(string text)
        {
            var l = new Label(); l.Text = text; l.AutoSize = true; l.ForeColor = Color.DimGray;
            l.MaximumSize = new Size(S(440), 0); l.Margin = new Padding(0, S(4), 0, S(4));
            return l;
        }

        public static Button Btn(string text, DialogResult dr)
        {
            var b = new Button(); b.Text = text; b.DialogResult = dr;
            b.AutoSize = true; b.MinimumSize = new Size(S(90), S(28));
            return b;
        }

        public static FlowLayoutPanel ButtonRow(params Button[] buttons)
        {
            var p = new FlowLayoutPanel();
            p.FlowDirection = FlowDirection.RightToLeft; p.AutoSize = true; p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.Anchor = AnchorStyles.Right; p.Margin = new Padding(0, S(10), 0, 0);
            p.Controls.AddRange(buttons);
            return p;
        }
    }

    static class AppIcon
    {
        static Icon small, large;
        public static Icon Small { get { return small ?? (small = Load(SystemInformation.SmallIconSize)); } }
        public static Icon Large { get { return large ?? (large = Load(SystemInformation.IconSize)); } }

        static Icon Load(Size size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("PassTyper.app.ico"))
                    if (s != null) return new Icon(s, size);
            }
            catch { }
            return SystemIcons.Shield;
        }
    }

    // ------------------------------------------------------- Credential dialog
    class CredentialDialog : Form
    {
        readonly TextBox tUser, tPw;
        readonly bool hasExisting;

        public CredentialDialog()
        {
            Profile cur = Store.Credential;
            hasExisting = cur != null && !string.IsNullOrEmpty(cur.Secret);
            Ui.Dialog(this, hasExisting ? "AnyDesk PassTyper - Change credential" : "AnyDesk PassTyper - Set credential");
            var root = Ui.Root(this);
            var t = Ui.Table();
            root.Controls.Add(t);

            tUser = Ui.Row(t, "Username:", new TextBox());
            tUser.Width = Ui.S(280);

            var pwPanel = new FlowLayoutPanel();
            pwPanel.AutoSize = true; pwPanel.WrapContents = false;
            tPw = new TextBox(); tPw.Width = Ui.S(210); tPw.UseSystemPasswordChar = true; tPw.Margin = new Padding(0);
            var show = new CheckBox(); show.Text = "Show"; show.AutoSize = true; show.Margin = new Padding(Ui.S(8), Ui.S(2), 0, 0);
            show.CheckedChanged += delegate { tPw.UseSystemPasswordChar = !show.Checked; };
            pwPanel.Controls.Add(tPw); pwPanel.Controls.Add(show);
            Ui.Row(t, hasExisting ? "New password:" : "Password:", pwPanel);

            Ui.Span(t, Ui.Note(hasExisting
                ? "Leave the password empty to keep the current one.\nUsername is only needed for \"User + Password\"."
                : "Username is only needed for \"User + Password\"."));

            var ok = Ui.Btn("Save", DialogResult.None);
            var cancel = Ui.Btn("Cancel", DialogResult.Cancel);
            root.Controls.Add(Ui.ButtonRow(cancel, ok));
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += delegate { OnSave(); };

            if (cur != null) tUser.Text = cur.Username;
            Shown += delegate { if (hasExisting) tPw.Focus(); else tUser.Focus(); };
        }

        void OnSave()
        {
            if (!hasExisting && tPw.TextLength == 0)
            {
                MessageBox.Show(this, "Enter the password.", "AnyDesk PassTyper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Profile p = Store.Credential;
            if (p == null) { p = new Profile { Id = "default", Name = "Default" }; Store.Profiles.Clear(); Store.Profiles.Add(p); }
            bool pwChanged = tPw.TextLength > 0;
            p.Username = tUser.Text.Trim();
            if (pwChanged)
            {
                char[] pw = tPw.Text.ToCharArray();
                try { p.Secret = Store.ProtectPassword(pw); }
                finally { Array.Clear(pw, 0, pw.Length); }
                tPw.Text = "";
            }
            p.Updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            Store.SaveProfiles();
            Store.Audit(pwChanged ? "CREDENTIAL SAVED (password changed)" : "CREDENTIAL SAVED (username only)");
            DialogResult = DialogResult.OK;
        }
    }

    // ------------------------------------------------------------------ About
    static class AppInfo
    {
        public const string Name = "AnyDesk PassTyper";
        public const string Author = "Marwen Mahmoud";
        public const string GitHub = "https://github.com/exentis-tech/AnydeskPassTyper";
        public static string Version
        {
            get { System.Version v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }
    }

    class AboutForm : Form
    {
        public AboutForm()
        {
            Ui.Dialog(this, "About " + AppInfo.Name);
            var root = Ui.Root(this);

            var head = new FlowLayoutPanel(); head.AutoSize = true; head.WrapContents = false;
            var pic = new PictureBox(); pic.Image = AppIcon.Large.ToBitmap(); pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.Size = new Size(Ui.S(48), Ui.S(48)); pic.Margin = new Padding(0, 0, Ui.S(12), 0);
            var title = new Label(); title.AutoSize = true;
            title.Font = new Font("Segoe UI Semibold", 14f);
            title.Text = AppInfo.Name; title.Margin = new Padding(0, Ui.S(8), 0, 0);
            head.Controls.Add(pic); head.Controls.Add(title);
            root.Controls.Add(head);

            root.Controls.Add(Ui.Note("Version " + AppInfo.Version));
            var lead = new Label(); lead.AutoSize = true; lead.MaximumSize = new Size(Ui.S(400), 0);
            lead.Text = "Types the stored admin credential into AnyDesk remote sessions as real keystrokes " +
                        "(UAC, secure desktop, logon screen) - only into AnyDesk, never via the clipboard.";
            lead.Margin = new Padding(0, Ui.S(6), 0, Ui.S(10));
            root.Controls.Add(lead);

            var by = new Label(); by.AutoSize = true; by.Font = Ui.Bold;
            by.Text = "Developed by " + AppInfo.Author;
            root.Controls.Add(by);

            var link = new LinkLabel(); link.AutoSize = true; link.Text = AppInfo.GitHub;
            link.Margin = new Padding(0, Ui.S(4), 0, 0);
            link.LinkClicked += delegate
            {
                try { Process.Start(new ProcessStartInfo(AppInfo.GitHub) { UseShellExecute = true }); } catch { }
            };
            root.Controls.Add(link);

            var ok = Ui.Btn("OK", DialogResult.OK);
            root.Controls.Add(Ui.ButtonRow(ok));
            AcceptButton = ok; CancelButton = ok;
        }
    }

    // ------------------------------------------------------------- Settings
    class SettingsForm : Form
    {
        public SettingsForm()
        {
            Ui.Dialog(this, "AnyDesk PassTyper - Settings");
            var root = Ui.Root(this);
            var t = Ui.Table();
            root.Controls.Add(t);

            var mode = Ui.Row(t, "Typing mode:", new ComboBox());
            mode.DropDownStyle = ComboBoxStyle.DropDownList; mode.Width = Ui.S(330);
            mode.Items.Add("Layout-aware keystrokes (recommended)");
            mode.Items.Add("Unicode characters");
            mode.SelectedIndex = Policy.EffectiveMode == "Unicode" ? 1 : 0;
            mode.Enabled = Policy.ForceMode == null;

            var layout = Ui.Row(t, "Target keyboard:", new ComboBox());
            layout.DropDownStyle = ComboBoxStyle.DropDownList; layout.Width = Ui.S(330);
            int sel = 0;
            for (int i = 0; i < Layouts.List.Length; i++)
            {
                layout.Items.Add(Layouts.List[i].Value);
                if (string.Equals(Layouts.List[i].Key, Policy.EffectiveLayout, StringComparison.OrdinalIgnoreCase)) sel = i;
            }
            layout.SelectedIndex = sel;
            layout.Enabled = Policy.ForceLayout == null;
            Ui.Span(t, Ui.Note("AnyDesk keyboard mode Translate/Automatic -> \"Auto\".  AnyDesk Mirror mode -> choose the REMOTE PC keyboard."));

            var delay = Ui.Row(t, "Delay between keys (ms):", new NumericUpDown());
            delay.Minimum = Math.Max(1, Policy.MinDelayMs); delay.Maximum = 500; delay.Width = Ui.S(80);
            delay.Value = Math.Max(delay.Minimum, Math.Min(delay.Maximum, Store.Settings.DelayMs));

            var autostart = new CheckBox(); autostart.Text = "Start with Windows"; autostart.AutoSize = true;
            autostart.Checked = Autostart.Enabled;
            Ui.Span(t, autostart);
            var bar = new CheckBox(); bar.Text = "Show the quick bar"; bar.AutoSize = true;
            bar.Checked = Store.Settings.ShowBar;
            Ui.Span(t, bar);

            Ui.Span(t, Ui.Note(
                "Types only into: " + string.Join(", ", Policy.AllowedProcesses) +
                (Policy.AllowedFromPolicy ? "  (set by IT policy)" : "") + "\n" +
                "Hotkeys: Ctrl+Shift+F9 password, Ctrl+Shift+F10 username + password\n" +
                "Data (encrypted for your Windows account): " + Store.Dir + "\n" +
                "Audit log: " + (Policy.Audit ? "on" : "off") + "\n" +
                AppInfo.Name + " " + AppInfo.Version + "  -  Developed by " + AppInfo.Author));

            var ok = Ui.Btn("Save", DialogResult.OK);
            var cancel = Ui.Btn("Cancel", DialogResult.Cancel);
            root.Controls.Add(Ui.ButtonRow(cancel, ok));
            AcceptButton = ok; CancelButton = cancel;

            ok.Click += delegate
            {
                if (Policy.ForceMode == null) Store.Settings.Mode = mode.SelectedIndex == 1 ? "Unicode" : "Layout";
                if (Policy.ForceLayout == null) Store.Settings.Layout = Layouts.List[layout.SelectedIndex].Key;
                Store.Settings.DelayMs = (int)delay.Value;
                Store.Settings.ShowBar = bar.Checked;
                Store.SaveSettings();
                try { Autostart.Enabled = autostart.Checked; } catch { }
            };
        }
    }

    // -------------------------------------------------------------- Quick bar
    //  Small always-on-top bar that never takes focus, so the AnyDesk window
    //  stays active while you click it.
    class QuickBar : Form
    {
        readonly TrayApp app;
        readonly Label dot, pwdBtn, bothBtn, editBtn, menuBtn, hideBtn, grip;
        readonly ToolTip tip = new ToolTip();
        readonly System.Windows.Forms.Timer flashTimer = new System.Windows.Forms.Timer();
        static readonly Color Bg = Color.FromArgb(36, 36, 40), Hover = Color.FromArgb(62, 62, 70);
        bool dragging; Point dragOffset;

        public QuickBar(TrayApp app)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Bg; ForeColor = Color.White;
            Font = Ui.Font;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Ui.S(2));

            var flow = new FlowLayoutPanel();
            flow.AutoSize = true; flow.AutoSizeMode = AutoSizeMode.GrowAndShrink; flow.WrapContents = false;
            flow.Margin = new Padding(0); flow.Padding = new Padding(0); flow.Location = new Point(Ui.S(2), Ui.S(2));
            Controls.Add(flow);

            grip = Make(flow, "⋮⋮", false); grip.Cursor = Cursors.SizeAll; grip.ForeColor = Color.Gray;
            tip.SetToolTip(grip, "Drag to move");
            dot = Make(flow, "●", false); dot.Padding = new Padding(Ui.S(4), Ui.S(6), 0, Ui.S(6));
            pwdBtn = Make(flow, "Password", true); pwdBtn.Font = Ui.Bold; pwdBtn.BackColor = Ui.Accent;
            bothBtn = Make(flow, "User + Password", true);
            editBtn = Make(flow, "✎ Change", true);
            menuBtn = Make(flow, "⚙", true);
            hideBtn = Make(flow, "–", true);

            tip.SetToolTip(pwdBtn, "Type the password into the AnyDesk session (Ctrl+Shift+F9)");
            tip.SetToolTip(bothBtn, "Type username, Tab, password (Ctrl+Shift+F10)");
            tip.SetToolTip(editBtn, "Change the stored username / password");
            tip.SetToolTip(menuBtn, "Settings");
            tip.SetToolTip(hideBtn, "Hide bar (reopen from the tray icon)");

            pwdBtn.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) app.TypeNow(false, true); };
            bothBtn.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) app.TypeNow(true, true); };
            editBtn.MouseClick += delegate { app.EditCredential(); };
            menuBtn.MouseClick += delegate { app.ShowMainMenu(menuBtn); };
            hideBtn.MouseClick += delegate { app.SetBarVisible(false); };

            grip.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                dragging = true; dragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
            };
            grip.MouseMove += delegate { if (dragging) Location = new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y); };
            grip.MouseUp += delegate
            {
                if (!dragging) return;
                dragging = false;
                Store.Settings.BarX = Left; Store.Settings.BarY = Top; Store.SaveSettings();
            };

            flashTimer.Interval = 900;
            flashTimer.Tick += delegate { flashTimer.Stop(); pwdBtn.BackColor = Ui.Accent; bothBtn.BackColor = Bg; };

            RefreshCredential();
            RefreshTarget();
        }

        Label Make(FlowLayoutPanel flow, string text, bool button)
        {
            var l = new Label();
            l.Text = text; l.AutoSize = true; l.ForeColor = Color.White; l.BackColor = Bg;
            l.Padding = new Padding(Ui.S(8), Ui.S(6), Ui.S(8), Ui.S(6));
            l.Margin = new Padding(Ui.S(1));
            l.TextAlign = ContentAlignment.MiddleCenter;
            if (button)
            {
                l.Cursor = Cursors.Hand;
                l.MouseEnter += delegate { if (l.BackColor == Bg) l.BackColor = Hover; };
                l.MouseLeave += delegate { if (l.BackColor == Hover) l.BackColor = Bg; };
            }
            flow.Controls.Add(l);
            return l;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/ | 0x00000008 /*WS_EX_TOPMOST*/;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Point p = new Point(Store.Settings.BarX, Store.Settings.BarY);
            bool onScreen = Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(p, new Size(Math.Min(Width, 80), Math.Min(Height, 20)))));
            if (Store.Settings.BarX == int.MinValue || !onScreen)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                p = new Point(wa.Right - Width - Ui.S(24), wa.Bottom - Height - Ui.S(24));
            }
            Location = p;
        }

        public void RefreshCredential()
        {
            Profile p = Store.Credential;
            bool hasPw = p != null && !string.IsNullOrEmpty(p.Secret);
            bool hasUser = hasPw && !string.IsNullOrEmpty(p.Username);
            pwdBtn.Enabled = hasPw; bothBtn.Enabled = hasUser;
            pwdBtn.ForeColor = hasPw ? Color.White : Color.Gray;
            bothBtn.ForeColor = hasUser ? Color.White : Color.Gray;
            editBtn.Text = hasPw ? "✎ Change" : "✎ Set credential";
            tip.SetToolTip(bothBtn, hasUser ? "Type " + p.Username + ", Tab, password (Ctrl+Shift+F10)" : "No username stored - click Change");
        }

        public void RefreshTarget()
        {
            bool ok = Typer.LastWindow != IntPtr.Zero && Native.IsWindow(Typer.LastWindow) && Policy.IsAllowed(Typer.LastProcess);
            dot.ForeColor = ok ? Color.FromArgb(60, 200, 110) : Color.FromArgb(120, 120, 120);
            tip.SetToolTip(dot, ok ? "Target: " + Typer.LastTitle : "No AnyDesk session selected - click into the AnyDesk window first");
        }

        public void Flash(bool success, bool both)
        {
            Label b = both ? bothBtn : pwdBtn;
            b.BackColor = success ? Color.FromArgb(40, 150, 80) : Color.FromArgb(190, 50, 50);
            flashTimer.Stop(); flashTimer.Start();
        }
    }

    // ---------------------------------------------------------------- TrayApp
    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray;
        readonly ContextMenuStrip trayMenu;
        readonly QuickBar bar;
        readonly HotkeyWindow hotkeys;
        readonly System.Windows.Forms.Timer tracker, deferred;
        bool deferredBoth;
        CredentialDialog openDialog;

        public TrayApp()
        {
            Policy.Load();
            bool firstRun = Store.Load();

            tray = new NotifyIcon();
            tray.Icon = AppIcon.Small;
            tray.Text = "AnyDesk PassTyper - by Marwen Mahmoud";
            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("...");
            trayMenu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMainMenu(trayMenu); e.Cancel = false; };
            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { deferredBoth = false; deferred.Stop(); deferred.Start(); } };
            tray.Visible = true;

            deferred = new System.Windows.Forms.Timer();
            deferred.Interval = 300;
            deferred.Tick += delegate { deferred.Stop(); TypeNow(deferredBoth, true); };

            bar = new QuickBar(this);

            tracker = new System.Windows.Forms.Timer();
            tracker.Interval = 200;
            tracker.Tick += delegate { if (Typer.TrackForeground() && bar.Visible) bar.RefreshTarget(); };
            tracker.Start();

            hotkeys = new HotkeyWindow();
            hotkeys.Pressed += delegate(int id) { Typer.TrackForeground(); TypeNow(id == 2, false); };
            hotkeys.Add(1, 0x0002 | 0x0004, 0x78);   // Ctrl+Shift+F9
            hotkeys.Add(2, 0x0002 | 0x0004, 0x79);   // Ctrl+Shift+F10

            if (firstRun)
            {
                try { Autostart.Enabled = true; } catch { }
                Store.SaveSettings();
            }
            if (Store.Settings.ShowBar) bar.Show();

            if (!HasCredential)
            {
                Notify("Welcome! Set the admin username and password.", ToolTipIcon.Info);
                EditCredential();
            }
        }

        static bool HasCredential
        {
            get { Profile p = Store.Credential; return p != null && !string.IsNullOrEmpty(p.Secret); }
        }

        // ---- typing ---------------------------------------------------------
        public void TypeNow(bool both, bool refocus)
        {
            Profile p = Store.Credential;
            if (!HasCredential) { Notify("No credential stored yet.", ToolTipIcon.Warning); EditCredential(); return; }

            IntPtr h = Typer.LastWindow;
            string proc = Typer.LastProcess;
            if (h == IntPtr.Zero || !Native.IsWindow(h))
            { Fail("Click into the AnyDesk session window first.", both); return; }
            if (!Policy.IsAllowed(proc))
            {
                Store.Audit("BLOCKED  target=" + proc + " '" + Typer.LastTitle + "'");
                Fail("Blocked: the last active window is \"" + proc + "\", not an AnyDesk session. Nothing was typed.", both);
                return;
            }
            if (Typer.CapsLockOn()) { Fail("Caps Lock is ON - turn it off and retry. Nothing was typed.", both); return; }
            if (both && string.IsNullOrEmpty(p.Username)) { Fail("No username stored - click Change to add one.", both); return; }

            char[] pw = null;
            string err;
            try
            {
                pw = Store.UnprotectPassword(p.Secret);
                err = Typer.Run(h, both ? p.Username : null, pw, Policy.EffectiveMode == "Unicode",
                                Policy.EffectiveLayout, Policy.EffectiveDelay, refocus);
            }
            catch (Exception ex) { err = "Could not decrypt the password (" + ex.Message + "). Set it again with Change."; }
            finally { if (pw != null) Array.Clear(pw, 0, pw.Length); }

            Store.Audit((both ? "TYPE USER+PWD" : "TYPE PWD") + "  target=" + proc +
                        " '" + Typer.LastTitle + "'  result=" + (err == null ? "OK" : "FAILED: " + err));
            if (err != null) { Fail(err, both); return; }

            if (bar.Visible) bar.Flash(true, both);
            else Notify("Typed " + (both ? "username + password." : "password."), ToolTipIcon.Info);
        }

        void Fail(string msg, bool both)
        {
            if (bar.Visible) bar.Flash(false, both);
            Notify(msg, ToolTipIcon.Warning);
        }

        void Notify(string msg, ToolTipIcon icon)
        {
            tray.ShowBalloonTip(4000, "AnyDesk PassTyper", msg, icon);
        }

        // ---- credential / settings -----------------------------------------
        public void EditCredential()
        {
            if (openDialog != null) { openDialog.Activate(); return; }
            using (openDialog = new CredentialDialog())
            {
                openDialog.ShowDialog();
            }
            openDialog = null;
            bar.RefreshCredential();
        }

        public void ShowSettings()
        {
            using (var f = new SettingsForm())
                if (f.ShowDialog() == DialogResult.OK) SetBarVisible(Store.Settings.ShowBar);
        }

        AboutForm aboutForm;
        public void ShowAbout()
        {
            if (aboutForm != null) { aboutForm.Activate(); return; }
            using (aboutForm = new AboutForm()) aboutForm.ShowDialog();
            aboutForm = null;
        }

        public void SetBarVisible(bool visible)
        {
            Store.Settings.ShowBar = visible;
            Store.SaveSettings();
            if (visible) { bar.RefreshCredential(); bar.RefreshTarget(); bar.Show(); }
            else bar.Hide();
        }

        // ---- menus ----------------------------------------------------------
        public void ShowMainMenu(Control anchor)
        {
            var m = new ContextMenuStrip();
            m.Font = Ui.Font;
            BuildMainMenu(m);
            m.Closed += delegate
            {
                var t = new System.Windows.Forms.Timer(); t.Interval = 500;
                t.Tick += delegate { t.Stop(); t.Dispose(); m.Dispose(); };
                t.Start();
            };
            m.Show(anchor, new Point(0, anchor.Height));
        }

        void BuildMainMenu(ContextMenuStrip m)
        {
            m.Items.Clear();
            Profile cur = Store.Credential;
            bool hasPw = HasCredential;
            bool hasUser = hasPw && !string.IsNullOrEmpty(cur.Username);

            var typePwd = new ToolStripMenuItem("Type password", null,
                delegate { deferredBoth = false; deferred.Stop(); deferred.Start(); });
            typePwd.Font = Ui.Bold; typePwd.ShortcutKeyDisplayString = "Ctrl+Shift+F9"; typePwd.Enabled = hasPw;
            var typeBoth = new ToolStripMenuItem("Type username + password", null,
                delegate { deferredBoth = true; deferred.Stop(); deferred.Start(); });
            typeBoth.ShortcutKeyDisplayString = "Ctrl+Shift+F10"; typeBoth.Enabled = hasUser;
            m.Items.Add(typePwd);
            m.Items.Add(typeBoth);
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(new ToolStripMenuItem(hasPw ? "Change username / password..." : "Set username / password...",
                null, delegate { EditCredential(); }));

            var kb = new ToolStripMenuItem("Target keyboard:  " + Layouts.NameOf(Policy.EffectiveLayout).Split('(')[0].Trim());
            kb.Enabled = Policy.ForceLayout == null && Policy.EffectiveMode != "Unicode";
            foreach (var kv in Layouts.List)
            {
                string key = kv.Key;
                var it = new ToolStripMenuItem(kv.Value, null, delegate { Store.Settings.Layout = key; Store.SaveSettings(); });
                it.Checked = string.Equals(key, Policy.EffectiveLayout, StringComparison.OrdinalIgnoreCase);
                kb.DropDownItems.Add(it);
            }
            m.Items.Add(kb);

            var showBar = new ToolStripMenuItem("Show quick bar", null, delegate { SetBarVisible(!bar.Visible); });
            showBar.Checked = bar.Visible;
            m.Items.Add(showBar);
            m.Items.Add(new ToolStripMenuItem("Settings...", null, delegate { ShowSettings(); }));
            m.Items.Add(new ToolStripMenuItem("Open audit log", null, delegate
            {
                if (File.Exists(Store.AuditPath)) Process.Start("notepad.exe", "\"" + Store.AuditPath + "\"");
                else Notify("No audit entries yet.", ToolTipIcon.Info);
            }));
            m.Items.Add(new ToolStripMenuItem("About...", null, delegate { ShowAbout(); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Exit", null, delegate { ExitThread(); }));
        }

        protected override void ExitThreadCore()
        {
            tracker.Stop();
            hotkeys.Dispose();
            tray.Visible = false;
            tray.Dispose();
            bar.Close();
            base.ExitThreadCore();
        }
    }
}
