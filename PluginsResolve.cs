// Plugins de DaVinci Resolve: 1) identifica los plugins instalados, 2) comprueba si hay
// versión nueva (winget, el actualizador oficial de Windows) y 3) los actualiza.
// Compilar: .\compilar-plugins.ps1
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// ───────────────────────────── Datos ─────────────────────────────

enum Estado { Pendiente, Actualizable, AlDia, Manual, Archivo, Actualizando, Actualizado, Error }

class Plugin
{
    public string Cat, Tipo, Nombre, Fabricante, Version, Ruta, Producto, Nota;
    public string WingetId, WingetNombre, Disponible;
    public Estado Estado = Estado.Pendiente;
    public bool Marcado;
}

class WingetRow { public string Name, Id, Version, Available, Source; }

static class Rutas
{
    static string E(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
    public static string CommonPF = E(Environment.SpecialFolder.CommonProgramFiles);
    public static string PF = E(Environment.SpecialFolder.ProgramFiles);
    public static string AppData = E(Environment.SpecialFolder.ApplicationData);
    public static string ProgramData = E(Environment.SpecialFolder.CommonApplicationData);

    public static string Ofx { get { return Path.Combine(CommonPF, @"OFX\Plugins"); } }
    public static string Vst3 { get { return Path.Combine(CommonPF, "VST3"); } }
    public static string[] Vst2 { get { return new[] { Path.Combine(PF, "VSTPlugins"), Path.Combine(PF, @"Steinberg\VSTPlugins"), Path.Combine(CommonPF, "VST2"), Path.Combine(CommonPF, @"Steinberg\VST2") }; } }
    public static string[] Fusion { get { return new[] { Path.Combine(AppData, @"Blackmagic Design\DaVinci Resolve\Support\Fusion"), Path.Combine(ProgramData, @"Blackmagic Design\DaVinci Resolve\Fusion") }; } }
    public static string Dctl { get { return Path.Combine(ProgramData, @"Blackmagic Design\DaVinci Resolve\Support\LUT"); } }
    public static string Workflow { get { return Path.Combine(ProgramData, @"Blackmagic Design\DaVinci Resolve\Support\Workflow Integration Plugins"); } }
}

static class Scanner
{
    public static string[] ResolveInstalado()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
            using (var un = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (un == null) continue;
                foreach (string sub in un.GetSubKeyNames())
                    using (var k = un.OpenSubKey(sub))
                    {
                        string dn = k == null ? null : k.GetValue("DisplayName") as string;
                        if (dn != null && dn.StartsWith("DaVinci Resolve", StringComparison.OrdinalIgnoreCase))
                            return new[] { dn, k.GetValue("DisplayVersion") as string ?? "", k.GetValue("InstallLocation") as string ?? "" };
                    }
            }
        return null;
    }

    static string Limpia(string s) { s = (s ?? "").Trim(); return s.Length == 0 ? null : s; }

    static void Info(Plugin p, string binario)
    {
        if (binario == null || !File.Exists(binario)) return;
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(binario);
            p.Fabricante = Limpia(vi.CompanyName);
            p.Producto = Limpia(vi.ProductName);
            string v = Limpia(vi.ProductVersion) ?? Limpia(vi.FileVersion);
            if (v != null) p.Version = v.Replace(", ", ".").Replace(',', '.');
        }
        catch { }
    }

    static List<string> Archivos(string dir, params string[] exts)
    {
        if (!Directory.Exists(dir)) return new List<string>();
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => exts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToList(); }
        catch { return new List<string>(); }
    }

    public static List<Plugin> Scan()
    {
        var list = new List<Plugin>();

        var res = ResolveInstalado();
        if (res != null)
            list.Add(new Plugin { Cat = "Programa", Tipo = "Programa principal", Nombre = res[0], Fabricante = "Blackmagic Design", Version = res[1], Ruta = res[2] });

        if (Directory.Exists(Rutas.Ofx))
            foreach (var b in Directory.GetDirectories(Rutas.Ofx, "*.ofx.bundle"))
            {
                var p = new Plugin { Cat = "OFX", Tipo = "Efecto de vídeo (OFX)", Nombre = Path.GetFileName(b).Replace(".ofx.bundle", ""), Ruta = b };
                Info(p, Archivos(b, ".ofx").FirstOrDefault());
                list.Add(p);
            }

        if (Directory.Exists(Rutas.Vst3))
        {
            var pend = new Stack<string>(); pend.Push(Rutas.Vst3);
            while (pend.Count > 0)
            {
                string d = pend.Pop(); string[] files, dirs;
                try { files = Directory.GetFiles(d, "*.vst3"); dirs = Directory.GetDirectories(d); } catch { continue; }
                foreach (var f in files) { var p = new Plugin { Cat = "VST", Tipo = "Audio (VST3)", Nombre = Path.GetFileNameWithoutExtension(f), Ruta = f }; Info(p, f); list.Add(p); }
                foreach (var sd in dirs)
                {
                    if (sd.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = new Plugin { Cat = "VST", Tipo = "Audio (VST3)", Nombre = Path.GetFileNameWithoutExtension(sd), Ruta = sd };
                        Info(p, Archivos(sd, ".vst3").FirstOrDefault());
                        list.Add(p);
                    }
                    else pend.Push(sd);
                }
            }
        }

        foreach (var dir in Rutas.Vst2.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var f in Archivos(dir, ".dll"))
            { var p = new Plugin { Cat = "VST", Tipo = "Audio (VST2)", Nombre = Path.GetFileNameWithoutExtension(f), Ruta = f }; Info(p, f); list.Add(p); }

        foreach (var root in Rutas.Fusion)
        {
            if (!Directory.Exists(root)) continue;
            if (Directory.Exists(Path.Combine(root, "Reactor")))
                list.Add(new Plugin { Cat = "Fusion", Tipo = "Fusion", Nombre = "Reactor", Fabricante = "We Suck Less", Ruta = Path.Combine(root, "Reactor"), Estado = Estado.Archivo, Nota = "Usa Reactor" });
            foreach (var f in Archivos(root, ".fuse", ".setting", ".lua", ".py", ".drfx"))
            {
                if (f.IndexOf(@"\Reactor\", StringComparison.OrdinalIgnoreCase) >= 0 && f.IndexOf(@"\Deploy\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string ext = Path.GetExtension(f).ToLowerInvariant();
                string tipo = ext == ".fuse" ? "Fusion · Fuse" : ext == ".setting" ? "Fusion · Macro" : ext == ".drfx" ? "Fusion · Plantilla" : "Fusion · Script";
                list.Add(new Plugin { Cat = "Fusion", Tipo = tipo, Nombre = Path.GetFileNameWithoutExtension(f), Ruta = f, Version = File.GetLastWriteTime(f).ToString("dd/MM/yyyy"), Estado = Estado.Archivo, Nota = "Archivo suelto" });
            }
        }

        foreach (var f in Archivos(Rutas.Dctl, ".dctl", ".dctle"))
            list.Add(new Plugin { Cat = "DCTL", Tipo = "Color (DCTL)", Nombre = Path.GetFileNameWithoutExtension(f), Ruta = f, Version = File.GetLastWriteTime(f).ToString("dd/MM/yyyy"), Estado = Estado.Archivo, Nota = "Archivo suelto" });

        if (Directory.Exists(Rutas.Workflow))
            foreach (var d in Directory.GetDirectories(Rutas.Workflow))
                list.Add(new Plugin { Cat = "Integracion", Tipo = "Integración", Nombre = Path.GetFileName(d), Ruta = d });

        return list;
    }
}

static class Winget
{
    public static int Run(string args, Action<string> onLine, out string output)
    {
        var psi = new ProcessStartInfo("winget", args + " --accept-source-agreements --disable-interactivity")
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        var sb = new StringBuilder();
        using (var p = Process.Start(psi))
        {
            p.ErrorDataReceived += (s, e) => { };
            p.BeginErrorReadLine();
            string line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                string clean = line.Split('\r').Last().TrimEnd();
                sb.AppendLine(clean);
                if (onLine != null && clean.Length > 0 && !Regex.IsMatch(clean, @"^[\s\-\\|/█▒]+$")) onLine(clean);
            }
            p.WaitForExit();
            output = sb.ToString();
            return p.ExitCode;
        }
    }

    public static List<WingetRow> Table(string args)
    {
        string text; Run(args, null, out text);
        var rows = new List<WingetRow>();
        var lines = text.Replace("\r", "").Split('\n');
        for (int i = 1; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], @"^-{10,}\s*$")) continue;
            var starts = Regex.Matches(lines[i - 1], @"\S+").Cast<Match>().Select(m => m.Index).ToList();
            if (starts.Count < 3) continue;
            for (int j = i + 1; j < lines.Length; j++)
            {
                string l = lines[j];
                if (l.Trim().Length == 0 || l.Length <= starts[2]) break;
                Func<int, string> col = c =>
                {
                    if (c >= starts.Count) return "";
                    int a = starts[c]; if (a >= l.Length) return "";
                    int b = c + 1 < starts.Count ? Math.Min(starts[c + 1], l.Length) : l.Length;
                    return l.Substring(a, b - a).Trim();
                };
                var r = new WingetRow { Name = col(0), Id = col(1), Version = col(2) };
                if (starts.Count >= 5) { r.Available = col(3); r.Source = col(4); } else { r.Available = ""; r.Source = col(3); }
                if (r.Id.Length > 0) rows.Add(r);
            }
        }
        return rows;
    }

    static string N(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]", ""); }

    public static WingetRow Match(Plugin p, List<WingetRow> rows)
    {
        if (p.Cat == "Programa") return rows.FirstOrDefault(r => Regex.IsMatch(r.Id + " " + r.Name, @"DaVinci\s*Resolve", RegexOptions.IgnoreCase));
        var names = new[] { p.Producto, p.Nombre }.Select(N).Where(x => x.Length >= 4).Distinct().ToList();
        foreach (var r in rows)
        {
            string rn = N(r.Name.TrimEnd('…')), rid = N(r.Id);
            if (names.Any(n => rn.Contains(n) || (rn.Length >= 4 && n.Contains(rn)) || rid.Contains(n))) return r;
        }
        return null;
    }

    // Paso 2: decide el estado de cada plugin.
    public static void Comprobar(List<Plugin> plugins, List<WingetRow> upgrades, List<WingetRow> instalados)
    {
        foreach (var p in plugins)
        {
            if (p.Estado == Estado.Archivo) continue;
            var u = Match(p, upgrades);
            if (u != null && u.Available.Length > 0)
            {
                p.WingetId = u.Id; p.WingetNombre = u.Name; p.Disponible = u.Available;
                if (u.Version.Length > 0 && u.Version != "Unknown") p.Version = u.Version.Replace("< ", "");
                p.Estado = Estado.Actualizable; p.Marcado = true;
                continue;
            }
            var i = Match(p, instalados.Where(r => r.Source.Length > 0).ToList());
            if (i != null)
            {
                p.WingetId = i.Id; p.WingetNombre = i.Name;
                if (i.Version.Length > 0 && i.Version != "Unknown") p.Version = i.Version;
                p.Estado = Estado.AlDia;
            }
            else p.Estado = Estado.Manual;
        }
    }
}

// ───────────────────────── Actualizar la app ─────────────────────────

static class Updater
{
    public const string Version = "1.0.0";
    public const string Repo = "SamHDQ/plugins-davinci-resolve";
    public static string RepoUrl { get { return "https://github.com/" + Repo; } }

    public class Release { public string Tag, Version, Notes, AssetUrl, PageUrl; public long Size; }

    static WebClient Client()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var wc = new WebClient { Encoding = Encoding.UTF8 };
        wc.Headers[HttpRequestHeader.UserAgent] = "PluginsResolve/" + Version;
        return wc;
    }

    public static Release Latest()
    {
        string json;
        using (var wc = Client())
        {
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            try { json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest"); }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.NotFound) throw new Exception("Todavía no hay ninguna versión publicada en GitHub.");
                throw new Exception("No se pudo conectar con GitHub: " + ex.Message);
            }
        }
        var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
        object o;
        var r = new Release
        {
            Tag = d.TryGetValue("tag_name", out o) ? Convert.ToString(o) : "",
            Notes = d.TryGetValue("body", out o) ? Convert.ToString(o) : "",
            PageUrl = d.TryGetValue("html_url", out o) ? Convert.ToString(o) : RepoUrl + "/releases"
        };
        r.Version = r.Tag.TrimStart('v', 'V');
        object[] assets = d.TryGetValue("assets", out o) ? o as object[] : null;
        if (assets != null)
            foreach (Dictionary<string, object> a in assets)
                if (Convert.ToString(a["name"]).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                { r.AssetUrl = Convert.ToString(a["browser_download_url"]); r.Size = Convert.ToInt64(a["size"]); break; }
        return r;
    }

    public static bool IsNewer(string v)
    {
        System.Version a, b;
        return System.Version.TryParse(v, out a) && System.Version.TryParse(Version, out b) && a > b;
    }

    // Descarga la versión nueva, la pone en lugar de esta y la abre.
    public static async Task Install(Release r, Action<int> progress)
    {
        if (r.AssetUrl == null) throw new Exception("La versión publicada no incluye el .exe.");
        var host = new Uri(r.AssetUrl).Host;
        if (!host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && !host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            throw new Exception("La descarga no viene de GitHub: " + host);

        string exe = Application.ExecutablePath, nuevo = exe + ".new", viejo = exe + ".old";
        try
        {
            using (var wc = Client())
            {
                wc.DownloadProgressChanged += (s, e) => progress(e.ProgressPercentage);
                await wc.DownloadFileTaskAsync(new Uri(r.AssetUrl), nuevo);
            }
        }
        catch (UnauthorizedAccessException) { throw new Exception("No tengo permiso para escribir en la carpeta de la app. Muévela a otra carpeta (por ejemplo Documentos) o descarga la versión nueva desde GitHub."); }

        var fi = new FileInfo(nuevo);
        byte[] head = new byte[2];
        using (var fs = File.OpenRead(nuevo)) fs.Read(head, 0, 2);
        if ((r.Size > 0 && fi.Length != r.Size) || head[0] != 'M' || head[1] != 'Z')
        { File.Delete(nuevo); throw new Exception("La descarga está incompleta o no es un programa válido. No se ha cambiado nada."); }

        try
        {
            if (File.Exists(viejo)) File.Delete(viejo);
            File.Move(exe, viejo);          // Windows deja renombrar un .exe en uso
            File.Move(nuevo, exe);
        }
        catch (Exception ex)
        {
            try { if (!File.Exists(exe) && File.Exists(viejo)) File.Move(viejo, exe); } catch { }
            try { File.Delete(nuevo); } catch { }
            throw new Exception("No se pudo reemplazar la app: " + ex.Message);
        }
        Process.Start(exe);
        Application.Exit();
    }

    // Borra la copia vieja que deja una actualización.
    public static void Limpiar()
    {
        string viejo = Application.ExecutablePath + ".old";
        if (!File.Exists(viejo)) return;
        Task.Run(() => { for (int i = 0; i < 20; i++) { try { File.Delete(viejo); return; } catch { System.Threading.Thread.Sleep(500); } } });
    }
}

static class Ajustes
{
    static string Archivo { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"PluginsResolve\ajustes.ini"); } }
    public static bool BuscarAlIniciar
    {
        get { try { return !File.Exists(Archivo) || !File.ReadAllText(Archivo).Contains("buscarAlIniciar=0"); } catch { return true; } }
        set { try { Directory.CreateDirectory(Path.GetDirectoryName(Archivo)); File.WriteAllText(Archivo, "buscarAlIniciar=" + (value ? "1" : "0")); } catch { } }
    }
}

// ───────────────────────────── Estilo ─────────────────────────────

static class T
{
    public static float S = 1f;
    public static int P(float v) { return (int)Math.Round(v * S); }
    public static readonly Color Bg = Color.FromArgb(20, 21, 24), Panel = Color.FromArgb(30, 31, 35), Row = Color.FromArgb(36, 37, 42), RowHover = Color.FromArgb(44, 46, 52),
        Border = Color.FromArgb(56, 58, 66), Text = Color.FromArgb(236, 236, 240), Sub = Color.FromArgb(150, 153, 164), Dim = Color.FromArgb(105, 108, 118),
        Accent = Color.FromArgb(242, 107, 29), Green = Color.FromArgb(63, 185, 80), Red = Color.FromArgb(248, 81, 73), Blue = Color.FromArgb(88, 150, 255),
        Purple = Color.FromArgb(163, 113, 247), Teal = Color.FromArgb(43, 179, 163), Yellow = Color.FromArgb(222, 170, 60);
    public static Font F(float size, FontStyle st = FontStyle.Regular) { return new Font("Segoe UI", size, st); }
    public static Font FS(float size) { return new Font("Segoe UI Semibold", size); }

    public static GraphicsPath RR(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        if (rad <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (var p = RR(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
    public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w = 1) { using (var p = RR(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p); }
    public static Color A(Color c, int a) { return Color.FromArgb(a, c); }
    public static void Hq(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; g.PixelOffsetMode = PixelOffsetMode.HighQuality; }
    public static void Txt(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl)
    { TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis); }

    public static Color CatColor(string cat)
    {
        switch (cat) { case "OFX": return Blue; case "VST": return Purple; case "Fusion": return Teal; case "DCTL": return Yellow; case "Programa": return Accent; default: return Sub; }
    }
    public static string CatAbbr(string cat)
    {
        switch (cat) { case "OFX": return "OFX"; case "VST": return "VST"; case "Fusion": return "FU"; case "DCTL": return "DC"; case "Programa": return "DR"; default: return "WI"; }
    }
}

// ───────────────────────────── Controles ─────────────────────────────

class FancyButton : Control
{
    public bool Primary; bool hover, down;
    public FancyButton() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true); Cursor = Cursors.Hand; Font = T.FS(10.5f); BackColor = Color.Transparent; }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; T.Hq(g); g.Clear(Parent != null ? Parent.BackColor : T.Bg);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f); float rad = T.P(8);
        Color fg;
        if (Primary)
        {
            Color c = !Enabled ? T.Border : down ? ControlPaint.Dark(T.Accent, 0.05f) : hover ? ControlPaint.Light(T.Accent, 0.15f) : T.Accent;
            T.Fill(g, r, rad, c); fg = Enabled ? Color.White : T.Dim;
        }
        else
        {
            T.Fill(g, r, rad, hover && Enabled ? T.RowHover : T.Row); T.Stroke(g, r, rad, T.Border); fg = Enabled ? T.Text : T.Dim;
        }
        T.Txt(g, Text, Font, ClientRectangle, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

class ProgressStrip : Control
{
    public bool Running; float off; Timer tm = new Timer { Interval = 16 };
    public ProgressStrip() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); tm.Tick += (s, e) => { off = (off + 0.012f) % 1.4f; Invalidate(); }; }
    public void Start() { Running = true; tm.Start(); Invalidate(); }
    public void Stop() { Running = false; tm.Stop(); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; T.Hq(g); g.Clear(Parent.BackColor);
        T.Fill(g, new RectangleF(0, 0, Width, Height), Height / 2f, T.Row);
        if (!Running) return;
        float w = Width * 0.3f, x = (off - 0.3f) * Width;
        g.SetClip(new Rectangle(0, 0, Width, Height));
        T.Fill(g, new RectangleF(x, 0, w, Height), Height / 2f, T.Accent);
    }
}

class Stepper : Control
{
    public int Current; // 0..2 ; 3 = todo hecho
    static readonly string[] Names = { "Identificar mis plugins", "Comprobar versiones", "Actualizar" };
    public Stepper() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; T.Hq(g); g.Clear(BackColor);
        int n = Names.Length, pad = T.P(24), seg = (Width - pad * 2) / n, d = T.P(28), cy = Height / 2;
        using (var f = T.FS(9.5f)) using (var fn = T.FS(10f))
            for (int i = 0; i < n; i++)
            {
                int x = pad + i * seg;
                bool done = i < Current, cur = i == Current;
                var c = new RectangleF(x, cy - d / 2f, d, d);
                if (done) { using (var b = new SolidBrush(T.Green)) g.FillEllipse(b, c); DrawCheck(g, c, Color.White); }
                else if (cur) { using (var b = new SolidBrush(T.Accent)) g.FillEllipse(b, c); T.Txt(g, (i + 1).ToString(), fn, Rectangle.Round(c), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
                else { using (var pen = new Pen(T.Border, T.P(2))) g.DrawEllipse(pen, c); T.Txt(g, (i + 1).ToString(), fn, Rectangle.Round(c), T.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
                var tr = new Rectangle(x + d + T.P(10), cy - T.P(12), seg - d - T.P(60), T.P(24));
                T.Txt(g, Names[i], f, tr, done || cur ? T.Text : T.Dim, TextFormatFlags.VerticalCenter);
                if (i < n - 1)
                {
                    int tw = TextRenderer.MeasureText(Names[i], f).Width;
                    int lx = x + d + T.P(18) + tw, rx = x + seg - T.P(10);
                    if (rx > lx) using (var pen = new Pen(done ? T.Green : T.Border, T.P(2))) g.DrawLine(pen, lx, cy, rx, cy);
                }
            }
    }
    public static void DrawCheck(Graphics g, RectangleF c, Color col)
    {
        using (var pen = new Pen(col, T.P(2.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(c.X + c.Width * .28f, c.Y + c.Height * .52f), new PointF(c.X + c.Width * .44f, c.Y + c.Height * .68f), new PointF(c.X + c.Width * .73f, c.Y + c.Height * .36f) });
    }
}

class Cards : Control
{
    public List<Tuple<string, string, Color>> Items = new List<Tuple<string, string, Color>>();
    public Cards() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; T.Hq(g); g.Clear(BackColor);
        if (Items.Count == 0) return;
        int gap = T.P(10), pad = T.P(24), w = (Width - pad * 2 - gap * (Items.Count - 1)) / Items.Count, h = Height - T.P(8);
        using (var fNum = T.FS(18f)) using (var fLab = T.F(8.5f))
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                var r = new RectangleF(pad + i * (w + gap), 0, w, h);
                T.Fill(g, r, T.P(10), T.Panel);
                T.Fill(g, new RectangleF(r.X + T.P(14), r.Y + T.P(14), T.P(4), h - T.P(28)), T.P(2), it.Item3);
                T.Txt(g, it.Item1, fNum, new Rectangle((int)r.X + T.P(26), (int)r.Y + T.P(6), w - T.P(30), T.P(36)), T.Text, TextFormatFlags.VerticalCenter);
                T.Txt(g, it.Item2, fLab, new Rectangle((int)r.X + T.P(26), (int)r.Y + T.P(40), w - T.P(30), T.P(20)), T.Sub, TextFormatFlags.Top);
            }
    }
}

class PluginRow : Control
{
    public Plugin P; bool hover; Point mouse;
    public event Action Changed;
    static ToolTip tip = new ToolTip();
    public PluginRow(Plugin p)
    {
        P = p; Height = T.P(60);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        tip.SetToolTip(this, (p.Ruta ?? "") + (p.Nota != null ? "\n" + p.Nota : "") + (p.WingetId != null ? "\nwinget: " + p.WingetId : ""));
    }
    Rectangle CheckRect() { return new Rectangle(T.P(16), (Height - T.P(20)) / 2, T.P(20), T.P(20)); }
    Rectangle pillRect;

    string PillText(out Color c)
    {
        switch (P.Estado)
        {
            case Estado.Actualizable: c = T.Accent; return "Nueva versión";
            case Estado.AlDia: c = T.Green; return "Al día";
            case Estado.Manual: c = T.Blue; return "Buscar en la web ↗";
            case Estado.Archivo: c = T.Dim; return P.Nota ?? "Archivo suelto";
            case Estado.Actualizando: c = T.Accent; return "Actualizando…";
            case Estado.Actualizado: c = T.Green; return "Actualizado ✓";
            case Estado.Error: c = T.Red; return "Error al actualizar";
            default: c = T.Dim; return "Sin comprobar";
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; T.Hq(g); g.Clear(Parent.BackColor);
        T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), T.P(10), hover ? T.RowHover : T.Row);

        // casilla
        if (P.Estado == Estado.Actualizable)
        {
            var cb = CheckRect();
            if (P.Marcado) { T.Fill(g, cb, T.P(5), T.Accent); Stepper.DrawCheck(g, cb, Color.White); }
            else T.Stroke(g, cb, T.P(5), T.Sub, T.P(1.5f));
        }

        // insignia de tipo
        var col = T.CatColor(P.Cat);
        var badge = new Rectangle(T.P(50), (Height - T.P(38)) / 2, T.P(38), T.P(38));
        T.Fill(g, badge, T.P(9), T.A(col, 40));
        using (var fb = T.FS(8f)) T.Txt(g, T.CatAbbr(P.Cat), fb, badge, col, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        // estado (píldora a la derecha)
        Color pc; string pt = PillText(out pc);
        using (var fp = T.FS(8.5f))
        {
            var sz = TextRenderer.MeasureText(pt, fp);
            pillRect = new Rectangle(Width - T.P(16) - sz.Width - T.P(22), (Height - T.P(28)) / 2, sz.Width + T.P(22), T.P(28));
            T.Fill(g, pillRect, T.P(14), T.A(pc, 38));
            T.Txt(g, pt, fp, pillRect, pc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // versión
        int vx = Width - T.P(380), vw = pillRect.X - vx - T.P(12);
        using (var fv = T.F(9.5f)) using (var fvb = T.FS(9.5f))
        {
            string inst = string.IsNullOrEmpty(P.Version) ? "—" : P.Version;
            if (P.Estado == Estado.Actualizable)
            {
                var r1 = new Rectangle(vx, T.P(10), vw, T.P(20)); var r2 = new Rectangle(vx, T.P(30), vw, T.P(20));
                T.Txt(g, "Tienes " + inst, fv, r1, T.Sub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                T.Txt(g, "Última " + P.Disponible, fvb, r2, T.Accent, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
            else if (P.Estado == Estado.Actualizado)
                T.Txt(g, "Versión " + (P.Disponible ?? inst), fvb, new Rectangle(vx, 0, vw, Height), T.Green, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            else
                T.Txt(g, (P.Estado == Estado.Archivo && P.Version != null ? "Fecha " : "Versión ") + inst, fv, new Rectangle(vx, 0, vw, Height), T.Sub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        // nombre y detalles
        int nx = T.P(102), nw = vx - nx - T.P(16);
        using (var fn = T.FS(10.5f)) T.Txt(g, P.Nombre, fn, new Rectangle(nx, T.P(9), nw, T.P(24)), T.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        using (var fs = T.F(8.5f)) T.Txt(g, (P.Fabricante ?? "Fabricante desconocido") + "  ·  " + P.Tipo, fs, new Rectangle(nx, T.P(32), nw, T.P(20)), T.Sub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }

    bool Clickable(Point pt) { return (P.Estado == Estado.Actualizable && CheckRect().Contains(pt)) || (P.Estado == Estado.Manual && pillRect.Contains(pt)); }
    protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; Cursor = Clickable(e.Location) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (P.Estado == Estado.Actualizable && (CheckRect().Contains(e.Location) || e.X < T.P(48))) { P.Marcado = !P.Marcado; Invalidate(); if (Changed != null) Changed(); }
        else if (P.Estado == Estado.Manual && pillRect.Contains(e.Location))
        {
            string q = ((P.Fabricante ?? "") + " " + (P.Producto ?? P.Nombre) + " plugin DaVinci Resolve última versión descargar").Trim();
            try { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(q)); } catch { }
        }
        base.OnMouseClick(e);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (P.Ruta == null || Clickable(e.Location)) return;
        try
        {
            if (Directory.Exists(P.Ruta) && !P.Ruta.EndsWith(".bundle") && !P.Ruta.EndsWith(".vst3")) Process.Start("explorer.exe", "\"" + P.Ruta + "\"");
            else Process.Start("explorer.exe", "/select,\"" + P.Ruta + "\"");
        }
        catch { }
    }
}

// ───────────────────────────── Ajustes ─────────────────────────────

class SettingsForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    FancyButton bCheck, bClose; Label lState; ProgressStrip prog; TextBox notes; CheckBox cAuto;
    Updater.Release found; bool busy;

    public SettingsForm(Updater.Release yaEncontrada)
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "Ajustes"; BackColor = T.Bg; ForeColor = T.Text; Font = T.F(9.5f);
        ClientSize = new Size(T.P(540), T.P(400));
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var title = new Label { Text = "Ajustes", Font = T.FS(16f), AutoSize = true, Location = new Point(T.P(24), T.P(18)) };
        var card = new Panel { Location = new Point(T.P(24), T.P(66)), Size = new Size(T.P(492), T.P(78)), BackColor = T.Panel };
        card.Paint += (s, e) =>
        {
            var g = e.Graphics; T.Hq(g);
            using (var f1 = T.FS(10.5f)) T.Txt(g, "Plugins de DaVinci Resolve  ·  versión " + Updater.Version, f1, new Rectangle(T.P(16), T.P(12), card.Width - T.P(32), T.P(24)), T.Text, TextFormatFlags.VerticalCenter);
        };
        var link = new LinkLabel { Text = "github.com/" + Updater.Repo, AutoSize = true, Location = new Point(T.P(14), T.P(44)), LinkColor = T.Blue, ActiveLinkColor = T.Accent, BackColor = T.Panel, Font = T.F(9.5f) };
        link.LinkClicked += (s, e) => { try { Process.Start(Updater.RepoUrl); } catch { } };
        card.Controls.Add(link);

        cAuto = new CheckBox { Text = "Buscar actualizaciones de la app al abrirla", AutoSize = true, Location = new Point(T.P(26), T.P(158)), Checked = Ajustes.BuscarAlIniciar, ForeColor = T.Text, BackColor = T.Bg };
        cAuto.CheckedChanged += (s, e) => Ajustes.BuscarAlIniciar = cAuto.Checked;

        lState = new Label { AutoSize = false, Location = new Point(T.P(24), T.P(192)), Size = new Size(T.P(492), T.P(24)), Font = T.FS(10f), ForeColor = T.Sub, Text = "Pulsa «Buscar actualizaciones» para ver si hay una versión nueva." };
        prog = new ProgressStrip { Location = new Point(T.P(24), T.P(220)), Size = new Size(T.P(492), T.P(4)) };
        notes = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(T.P(24), T.P(232)), Size = new Size(T.P(492), T.P(90)), BackColor = T.Panel, ForeColor = T.Sub, BorderStyle = BorderStyle.None, Visible = false };

        bCheck = new FancyButton { Primary = true, Text = "Buscar actualizaciones", Size = new Size(T.P(240), T.P(44)), Location = new Point(T.P(276), T.P(336)) };
        bClose = new FancyButton { Text = "Cerrar", Size = new Size(T.P(130), T.P(44)), Location = new Point(T.P(134), T.P(336)) };
        bCheck.Click += (s, e) => { if (busy) return; if (found != null) Instalar(); else Buscar(); };
        bClose.Click += (s, e) => { if (!busy) Close(); };

        Controls.AddRange(new Control[] { title, card, cAuto, lState, prog, notes, bCheck, bClose });
        if (yaEncontrada != null) Shown += (s, e) => Mostrar(yaEncontrada);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4); int c = T.Bg.R | (T.Bg.G << 8) | (T.Bg.B << 16); DwmSetWindowAttribute(Handle, 35, ref c, 4); } catch { }
    }

    void State(string s, Color c) { lState.Text = s; lState.ForeColor = c; }

    void Mostrar(Updater.Release r)
    {
        if (Updater.IsNewer(r.Version))
        {
            found = r;
            State("Hay una versión nueva: " + r.Version + "  (tienes " + Updater.Version + ")", T.Accent);
            if (!string.IsNullOrWhiteSpace(r.Notes)) { notes.Text = r.Notes.Replace("\r\n", "\n").Replace("\n", Environment.NewLine); notes.Visible = true; }
            bCheck.Text = "Actualizar a " + r.Version + "  →";
        }
        else State("Tienes la última versión (" + Updater.Version + ").", T.Green);
    }

    async void Buscar()
    {
        busy = true; bCheck.Enabled = false; prog.Start(); State("Consultando GitHub…", T.Sub);
        try { var r = await Task.Run(() => Updater.Latest()); Mostrar(r); }
        catch (Exception ex) { State(ex.Message, T.Red); }
        finally { busy = false; bCheck.Enabled = true; prog.Stop(); }
    }

    async void Instalar()
    {
        if (MessageBox.Show(this, "Se descargará la versión " + found.Version + " desde GitHub y la app se reiniciará.\n\n¿Continuar?", "Actualizar la app",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        busy = true; bCheck.Enabled = bClose.Enabled = false; prog.Start();
        try { await Updater.Install(found, p => { if (IsHandleCreated) BeginInvoke(new Action(() => State("Descargando… " + p + "%", T.Sub))); }); }
        catch (Exception ex)
        {
            State(ex.Message, T.Red);
            busy = false; bCheck.Enabled = bClose.Enabled = true; prog.Stop();
        }
    }
}

// ───────────────────────────── Ventana ─────────────────────────────

class MainForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    Stepper stepper; Cards cards; FlowLayoutPanel list; Panel bottom, logPanel;
    FancyButton bMain, bAgain; Label lStatus, lSub, lDetails; ProgressStrip prog; TextBox log;
    List<Plugin> plugins = new List<Plugin>();
    bool busy; int fase; // 0 identificar, 1 comprobar, 2 actualizar, 3 hecho

    public MainForm()
    {
        using (var gr = CreateGraphics()) T.S = gr.DpiX / 96f;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Plugins de DaVinci Resolve";
        BackColor = T.Bg; ForeColor = T.Text; Font = T.F(9.5f);
        ClientSize = new Size(T.P(980), T.P(700)); MinimumSize = new Size(T.P(820), T.P(560));
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // cabecera
        var header = new Panel { Dock = DockStyle.Top, Height = T.P(84), BackColor = T.Bg };
        header.Paint += (s, e) =>
        {
            var g = e.Graphics; T.Hq(g);
            T.Fill(g, new RectangleF(T.P(24), T.P(22), T.P(42), T.P(42)), T.P(11), T.Accent);
            using (var fb = T.FS(13f)) T.Txt(g, "DR", fb, new Rectangle(T.P(24), T.P(22), T.P(42), T.P(42)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var ft = T.FS(17f)) T.Txt(g, "Plugins de DaVinci Resolve", ft, new Rectangle(T.P(80), T.P(16), header.Width - T.P(100), T.P(32)), T.Text, TextFormatFlags.VerticalCenter);
        };
        lSub = new Label { AutoSize = false, Location = new Point(T.P(81), T.P(48)), Size = new Size(T.P(860), T.P(22)), ForeColor = T.Sub, Font = T.F(9.5f), Text = "Preparando…", Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        header.Controls.Add(lSub);
        bSettings = new FancyButton { Text = "⚙  Ajustes", Font = T.FS(9.5f), Size = new Size(T.P(130), T.P(38)), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        header.Layout += (s, e) => { bSettings.Location = new Point(header.ClientSize.Width - T.P(24) - bSettings.Width, T.P(24)); lSub.Width = bSettings.Left - lSub.Left - T.P(12); };
        bSettings.Click += (s, e) => { using (var f = new SettingsForm(updateFound)) f.ShowDialog(this); };
        header.Controls.Add(bSettings);

        stepper = new Stepper { Dock = DockStyle.Top, Height = T.P(56), BackColor = T.Bg };
        cards = new Cards { Dock = DockStyle.Top, Height = T.P(84), BackColor = T.Bg };

        list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = T.Bg, Padding = new Padding(T.P(18), T.P(6), T.P(6), T.P(6)) };
        typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(list, true, null);
        list.SizeChanged += (s, e) => AjustaFilas();
        list.Paint += (s, e) =>
        {
            if (list.Controls.Count > 0 || busy) return;
            var g = e.Graphics; T.Hq(g);
            var r = new Rectangle(0, list.Height / 2 - T.P(50), list.Width, T.P(30));
            using (var f1 = T.FS(12f)) T.Txt(g, fase == 0 ? "Buscando tus plugins…" : "No he encontrado plugins de DaVinci Resolve en este PC", f1, r, T.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            r.Y += T.P(32); r.Height = T.P(44);
            using (var f2 = T.F(9.5f)) T.Txt(g, "Se revisan las carpetas de efectos OFX, audio VST, Fusion, DCTL e integraciones.\nCuando instales DaVinci Resolve o algún plugin, pulsa «Volver a identificar».", f2, r, T.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        };

        // barra inferior
        bottom = new Panel { Dock = DockStyle.Bottom, Height = T.P(92), BackColor = T.Panel };
        prog = new ProgressStrip { Location = new Point(T.P(24), T.P(14)), Size = new Size(T.P(932), T.P(4)), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        lStatus = new Label { AutoSize = false, Location = new Point(T.P(24), T.P(30)), Size = new Size(T.P(520), T.P(26)), ForeColor = T.Text, Font = T.FS(10.5f), Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        lDetails = new Label { AutoSize = true, Location = new Point(T.P(24), T.P(58)), ForeColor = T.Sub, Font = T.F(9f), Text = "Ver detalles ▸", Cursor = Cursors.Hand };
        lDetails.Click += (s, e) => ToggleLog();
        bMain = new FancyButton { Primary = true, Size = new Size(T.P(250), T.P(46)), Anchor = AnchorStyles.Right | AnchorStyles.Top, Text = "Identificando…" };
        bAgain = new FancyButton { Size = new Size(T.P(190), T.P(46)), Anchor = AnchorStyles.Right | AnchorStyles.Top, Text = "Volver a identificar" };
        bMain.Location = new Point(bottom.Width - T.P(24) - bMain.Width, T.P(30)); // se recoloca en Layout
        bottom.Layout += (s, e) =>
        {
            bMain.Location = new Point(bottom.ClientSize.Width - T.P(24) - bMain.Width, T.P(28));
            bAgain.Location = new Point(bMain.Left - T.P(12) - bAgain.Width, T.P(28));
            prog.Width = bottom.ClientSize.Width - T.P(48);
            lStatus.Width = Math.Max(T.P(100), bAgain.Left - T.P(40));
        };
        bMain.Click += (s, e) => { if (!busy && bMain.Enabled) Principal(); };
        bAgain.Click += (s, e) => { if (!busy && bAgain.Enabled) Identificar(); };
        bottom.Controls.AddRange(new Control[] { prog, lStatus, lDetails, bMain, bAgain });

        logPanel = new Panel { Dock = DockStyle.Bottom, Height = T.P(130), BackColor = T.Bg, Padding = new Padding(T.P(24), T.P(4), T.P(24), T.P(8)), Visible = false };
        log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = T.Panel, ForeColor = T.Sub, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
        logPanel.Controls.Add(log);

        Controls.Add(list); Controls.Add(logPanel); Controls.Add(bottom); Controls.Add(cards); Controls.Add(stepper); Controls.Add(header);
        Shown += (s, e) => { Identificar(); BuscarActualizacionApp(); };
    }

    FancyButton bSettings;
    Updater.Release updateFound;

    // Al abrir: si hay una versión nueva de la app, lo avisa en el botón de Ajustes.
    async void BuscarActualizacionApp()
    {
        if (Program.Demo || !Ajustes.BuscarAlIniciar) return;
        try
        {
            var r = await Task.Run(() => Updater.Latest());
            if (Updater.IsNewer(r.Version)) { updateFound = r; bSettings.Primary = true; bSettings.Text = "⬆  Versión " + r.Version; bSettings.Width = T.P(170); bSettings.Parent.PerformLayout(); bSettings.Invalidate(); }
        }
        catch { } // sin conexión o sin versiones publicadas: no molestar
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int on = 1; if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4);
            // Windows 11: barra de título del mismo color que la app, aunque Windows use color de énfasis
            int caption = T.Bg.R | (T.Bg.G << 8) | (T.Bg.B << 16); DwmSetWindowAttribute(Handle, 35, ref caption, 4);
            int text = T.Text.R | (T.Text.G << 8) | (T.Text.B << 16); DwmSetWindowAttribute(Handle, 36, ref text, 4);
            int border = T.Border.R | (T.Border.G << 8) | (T.Border.B << 16); DwmSetWindowAttribute(Handle, 34, ref border, 4);
        }
        catch { }
    }

    void Log(string s)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(Log), s); return; }
        log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + Environment.NewLine);
    }

    void Status(string s, Color c) { lStatus.Text = s; lStatus.ForeColor = c; }

    void ToggleLog() { logPanel.Visible = !logPanel.Visible; lDetails.Text = logPanel.Visible ? "Ocultar detalles ▾" : "Ver detalles ▸"; }

    void SetBusy(bool b, string mainText = null)
    {
        busy = b;
        if (b) prog.Start(); else prog.Stop();
        bAgain.Enabled = !b;
        if (mainText != null) bMain.Text = mainText;
        if (b) bMain.Enabled = false;
        list.Invalidate();
    }

    void AjustaFilas()
    {
        int w = list.ClientSize.Width - list.Padding.Horizontal - T.P(4);
        foreach (Control c in list.Controls) c.Width = Math.Max(T.P(500), w);
    }

    void MostrarLista(IEnumerable<Plugin> ps)
    {
        list.SuspendLayout();
        foreach (Control c in list.Controls.Cast<Control>().ToList()) c.Dispose();
        list.Controls.Clear();
        foreach (var p in ps)
        {
            var row = new PluginRow(p) { Margin = new Padding(0, T.P(3), 0, T.P(3)) };
            row.Changed += ActualizaBoton;
            list.Controls.Add(row);
        }
        AjustaFilas();
        list.ResumeLayout();
        list.Invalidate();
    }

    void ActualizaCards()
    {
        Func<string, int> n = c => plugins.Count(p => p.Cat == c);
        cards.Items = new List<Tuple<string, string, Color>> {
            Tuple.Create(plugins.Count.ToString(), "Total encontrados", T.Text),
            Tuple.Create(n("OFX").ToString(), "Efectos de vídeo (OFX)", T.Blue),
            Tuple.Create(n("VST").ToString(), "Audio (VST)", T.Purple),
            Tuple.Create((n("Fusion") + n("DCTL") + n("Integracion")).ToString(), "Fusion, DCTL y otros", T.Teal),
            Tuple.Create(fase >= 2 ? plugins.Count(p => p.Estado == Estado.Actualizable).ToString() : "—", "Con versión nueva", T.Accent),
        };
        cards.Invalidate();
    }

    void ActualizaBoton()
    {
        if (busy) return;
        int marcados = plugins.Count(p => p.Estado == Estado.Actualizable && p.Marcado);
        int nuevos = plugins.Count(p => p.Estado == Estado.Actualizable);
        if (fase == 1) { bMain.Text = "Comprobar versiones  →"; bMain.Enabled = plugins.Any(p => p.Estado != Estado.Archivo); }
        else if (fase == 2)
        {
            if (nuevos == 0) { bMain.Text = "Todo al día ✓"; bMain.Enabled = false; }
            else { bMain.Text = marcados == 0 ? "Marca algún plugin" : "Actualizar " + marcados + (marcados == 1 ? " plugin" : " plugins") + "  →"; bMain.Enabled = marcados > 0; }
        }
        else if (fase == 3) { bMain.Text = "Comprobar de nuevo"; bMain.Enabled = true; }
    }

    static int Orden(string cat) { return Array.IndexOf(new[] { "Programa", "OFX", "VST", "Fusion", "DCTL", "Integracion" }, cat); }

    void Principal()
    {
        if (fase == 1 || fase == 3) Comprobar();
        else if (fase == 2) Actualizar();
    }

    async void Identificar()
    {
        if (busy) return;
        fase = 0; stepper.Current = 0; stepper.Invalidate();
        plugins = new List<Plugin>(); MostrarLista(plugins); ActualizaCards();
        SetBusy(true, "Identificando…");
        Status("Paso 1 · Buscando los plugins que tienes instalados…", T.Text);
        try
        {
            var res = await Task.Run(() => Scanner.ResolveInstalado());
            lSub.Text = res != null ? "DaVinci Resolve " + res[1] + " instalado · Revisa tus plugins y actualízalos a la última versión"
                                    : "DaVinci Resolve no está instalado en este PC · Se revisan igualmente las carpetas de plugins";
            plugins = await Task.Run(() => Scanner.Scan());
            Log("Identificados " + plugins.Count + " elementos.");
            fase = 1; stepper.Current = 1; stepper.Invalidate();
            MostrarLista(plugins.OrderBy(p => Orden(p.Cat)).ThenBy(p => p.Nombre));
            ActualizaCards();
            if (plugins.Count == 0) Status("No hay plugins de DaVinci Resolve en este PC.", T.Sub);
            else Status("Tienes " + plugins.Count + (plugins.Count == 1 ? " plugin" : " plugins") + ". Siguiente paso: comprobar si hay versiones nuevas.", T.Text);
        }
        catch (Exception ex) { Log("Error: " + ex.Message); Status("Error: " + ex.Message, T.Red); }
        finally
        {
            SetBusy(false); ActualizaBoton();
            if (plugins.Count == 0) { bMain.Text = "Comprobar versiones  →"; bMain.Enabled = false; }
            else if (Program.Demo && fase == 1) BeginInvoke(new Action(Comprobar));
        }
    }

    async void Comprobar()
    {
        if (busy) return;
        SetBusy(true, "Comprobando…");
        stepper.Current = 1; stepper.Invalidate();
        Status("Paso 2 · Consultando las últimas versiones en las fuentes oficiales…", T.Text);
        try
        {
            foreach (var p in plugins) if (p.Estado != Estado.Archivo) { p.Estado = Estado.Pendiente; p.Marcado = false; p.Disponible = null; p.WingetId = null; }
            var up = await Task.Run(() => Winget.Table("upgrade --include-unknown"));
            Log("winget: " + up.Count + " programas con versión nueva en este PC.");
            var inst = await Task.Run(() => Winget.Table("list"));
            Log("winget: " + inst.Count + " programas instalados reconocidos.");
            Winget.Comprobar(plugins, up, inst);
            fase = 2; stepper.Current = 2; stepper.Invalidate();
            MostrarLista(plugins.OrderBy(p => p.Estado == Estado.Actualizable ? 0 : p.Estado == Estado.Manual ? 1 : p.Estado == Estado.AlDia ? 2 : 3).ThenBy(p => Orden(p.Cat)).ThenBy(p => p.Nombre));
            ActualizaCards();
            int n = plugins.Count(p => p.Estado == Estado.Actualizable), man = plugins.Count(p => p.Estado == Estado.Manual);
            if (n > 0) Status(n + (n == 1 ? " plugin tiene" : " plugins tienen") + " versión nueva. Ya están marcados: pulsa Actualizar.", T.Accent);
            else Status("No hay actualizaciones automáticas pendientes." + (man > 0 ? " " + man + " se revisan en la web del fabricante." : ""), T.Green);
        }
        catch (Exception ex) { Log("Error: " + ex.Message); Status("No se pudo comprobar: " + ex.Message, T.Red); fase = 1; stepper.Current = 1; stepper.Invalidate(); MostrarLista(plugins); }
        finally { SetBusy(false); ActualizaBoton(); }
    }

    async void Actualizar()
    {
        var sel = plugins.Where(p => p.Estado == Estado.Actualizable && p.Marcado).GroupBy(p => p.WingetId).Select(g => g.ToList()).ToList();
        if (sel.Count == 0 || busy) return;
        string lista = string.Join("\n", sel.Select(g => "•  " + g[0].WingetNombre + "   " + (g[0].Version ?? "?") + "  →  " + g[0].Disponible));
        if (MessageBox.Show(this, "Se actualizarán a la última versión, desde su fuente oficial:\n\n" + lista +
            "\n\nCierra DaVinci Resolve antes de continuar. Windows puede pedirte permiso de administrador para cada uno.\n\n¿Continuar?",
            "Actualizar plugins", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        SetBusy(true, "Actualizando…");
        int ok = 0, fail = 0, k = 0;
        foreach (var grupo in sel)
        {
            k++;
            var p0 = grupo[0];
            foreach (var p in grupo) p.Estado = Estado.Actualizando;
            list.Controls.Cast<PluginRow>().Where(r => grupo.Contains(r.P)).ToList().ForEach(r => { r.Invalidate(); list.ScrollControlIntoView(r); });
            Status("Paso 3 · Actualizando " + p0.WingetNombre + "  (" + k + " de " + sel.Count + ")…", T.Text);
            Log("== " + p0.WingetNombre + " (" + p0.WingetId + ")");
            string id = p0.WingetId, outp = null;
            int code = await Task.Run(() => Winget.Run("upgrade --id \"" + id + "\" -e --silent --accept-package-agreements", Log, out outp));
            bool good = code == 0;
            foreach (var p in grupo) { p.Estado = good ? Estado.Actualizado : Estado.Error; p.Marcado = false; if (good) p.Version = p.Disponible; }
            Log(good ? "   Actualizado." : "   Falló (código " + code + ").");
            if (good) ok++; else fail++;
            list.Controls.Cast<PluginRow>().Where(r => grupo.Contains(r.P)).ToList().ForEach(r => r.Invalidate());
        }
        fase = 3; stepper.Current = 3; stepper.Invalidate();
        SetBusy(false); ActualizaBoton(); ActualizaCards();
        if (fail == 0) Status("Listo: " + ok + (ok == 1 ? " plugin actualizado" : " plugins actualizados") + " a la última versión.", T.Green);
        else { Status(ok + " actualizados, " + fail + " con error. Abre «Ver detalles» para ver qué pasó.", T.Red); if (!logPanel.Visible) ToggleLog(); }
    }

    // Acceso para pruebas
    public void PruebaComprobar() { BeginInvoke(new Action(Comprobar)); }
    public bool Ocupado { get { return busy; } }
}

static class Program
{
    public static bool Demo;

    [STAThread]
    static int Main(string[] args)
    {
        // Demostración con plugins de prueba: PluginsResolve.exe --demo carpetaFalsa
        if (args.Length >= 2 && args[0] == "--demo")
        {
            Demo = true; string r = args[1];
            Rutas.CommonPF = Path.Combine(r, "CommonPF"); Rutas.PF = Path.Combine(r, "PF");
            Rutas.AppData = Path.Combine(r, "AppData"); Rutas.ProgramData = Path.Combine(r, "ProgramData");
        }
        else Updater.Limpiar();

        // Actualizar sin ventana: PluginsResolve.exe --actualizar  (código 0 = actualizada o ya al día)
        if (args.Length >= 1 && args[0] == "--actualizar")
        {
            try
            {
                var r = Updater.Latest();
                if (!Updater.IsNewer(r.Version)) return 0;
                Updater.Install(r, p => { }).GetAwaiter().GetResult();
                return 0;
            }
            catch { return 1; }
        }
        // Prueba sin ventana: PluginsResolve.exe --selftest salida.txt [carpetaFalsa]
        if (args.Length >= 2 && args[0] == "--selftest")
        {
            var sb = new StringBuilder();
            try
            {
                if (args.Length >= 3)
                {
                    string r = args[2];
                    Rutas.CommonPF = Path.Combine(r, "CommonPF"); Rutas.PF = Path.Combine(r, "PF");
                    Rutas.AppData = Path.Combine(r, "AppData"); Rutas.ProgramData = Path.Combine(r, "ProgramData");
                }
                var ps = Scanner.Scan();
                sb.AppendLine("Identificados=" + ps.Count);
                var up = Winget.Table("upgrade --include-unknown");
                var inst = Winget.Table("list");
                sb.AppendLine("winget upgrade=" + up.Count + " list=" + inst.Count + " ej list: " + string.Join(" ; ", inst.Take(2).Select(x => x.Name + "|" + x.Id + "|" + x.Version + "|" + x.Available + "|" + x.Source)));
                Winget.Comprobar(ps, up, inst);
                foreach (var p in ps)
                    sb.AppendLine(p.Cat + " | " + p.Nombre + " | " + p.Fabricante + " | v" + p.Version + " | " + p.Estado + " | " + (p.WingetId ?? "-") + " -> " + (p.Disponible ?? "-"));
            }
            catch (Exception ex) { sb.AppendLine("ERROR: " + ex); }
            File.WriteAllText(args[1], sb.ToString());
            return 0;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
        return 0;
    }
}
