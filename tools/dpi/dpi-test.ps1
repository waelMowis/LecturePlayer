# Runs the layout check at a given Windows display scale (CI machine only: it changes the primary screen).
param([string]$Exe = 'smoke\LecturePlayer.exe', [int]$Scale = 200, [int]$Width = 1920, [int]$Height = 1080)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class Dpi {
  [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
  [StructLayout(LayoutKind.Sequential)] struct Header { public int type; public int size; public LUID adapter; public uint id; }
  [StructLayout(LayoutKind.Sequential)] struct Get { public Header h; public int min, cur, max; }
  [StructLayout(LayoutKind.Sequential)] struct Set { public Header h; public int rel; }
  [StructLayout(LayoutKind.Sequential)] struct Path { public LUID sAdapter; public uint sId; public uint sMode; public uint sFlags;
    public LUID tAdapter; public uint tId; public uint tMode; public uint tech, rot, scal, num, den, scan; public int avail; public uint tFlags; public uint flags; }
  [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out uint p, out uint m);
  [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref uint p, [Out] Path[] paths, ref uint m, IntPtr modes, IntPtr topo);
  [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Get g);
  [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Set s);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DEVMODE {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev; public short v1, v2, size, extra; public int fields; public int x, y, o, fo; public short c, d, yr, tt, co;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form; public short log; public int bpp, w, h, fl, hz, a1, a2, a3, a4, a5, a6, a7, a8; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string n, int i, ref DEVMODE d);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(ref DEVMODE d, int f);
  static readonly int[] Steps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };
  public static string Resolution(int w, int h) {
    var d = new DEVMODE(); d.size = (short)Marshal.SizeOf(typeof(DEVMODE)); var seen = new SortedSet<string>();
    int r = -99;
    for (int i = 0; EnumDisplaySettings(null, i, ref d); i++) { seen.Add(d.w + "x" + d.h); if (r != 0 && d.w == w && d.h == h) r = ChangeDisplaySettings(ref d, 0); }
    return "set " + w + "x" + h + " = " + r + " | modes " + string.Join(" ", seen);
  }
  public static string SetScale(int pct) {
    uint p, m; GetDisplayConfigBufferSizes(2, out p, out m);
    var paths = new Path[p]; var modes = Marshal.AllocHGlobal((int)m * 64);
    int q = QueryDisplayConfig(2, ref p, paths, ref m, modes, IntPtr.Zero);
    if (q != 0 || p == 0) return "query failed " + q;
    var g = new Get(); g.h.type = -3; g.h.size = Marshal.SizeOf(typeof(Get)); g.h.adapter = paths[0].sAdapter; g.h.id = paths[0].sId;
    int r1 = DisplayConfigGetDeviceInfo(ref g);
    int rec = -g.min, want = Array.IndexOf(Steps, pct), max = rec + g.max;
    var s = new Set(); s.h = g.h; s.h.type = -4; s.h.size = Marshal.SizeOf(typeof(Set)); s.rel = Math.Min(want, max) - rec;
    int r2 = DisplayConfigSetDeviceInfo(ref s);
    return "get " + r1 + " recommended " + (rec >= 0 && rec < Steps.Length ? Steps[rec] : -1) + "% max " + (max >= 0 && max < Steps.Length ? Steps[max] : -1) + "% asked " + pct + "% -> set " + r2;
  }
}
'@
Write-Host ('resolution: ' + [Dpi]::Resolution($Width, $Height))
Start-Sleep 2
Write-Host ('scale: ' + [Dpi]::SetScale($Scale))
Start-Sleep 3
$p = Start-Process -FilePath $Exe -ArgumentList '--layout-test' -PassThru -RedirectStandardOutput layout-out.txt -RedirectStandardError layout-err.txt
$hung = -not $p.WaitForExit(150000)
if ($hung) {
  Add-Type -AssemblyName System.Windows.Forms, System.Drawing
  $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Jpeg)
  $s = [Convert]::ToBase64String($ms.ToArray()); $n = 0
  for ($i = 0; $i -lt $s.Length; $i += 3000) { Write-Host "SMOKESHOT hung-$Width.jpg $n $($s.Substring($i, [Math]::Min(3000, $s.Length - $i)))"; $n++ }
  $p.Kill(); Start-Sleep 2
}
Get-Content layout-out.txt, layout-err.txt -Encoding utf8 -ErrorAction SilentlyContinue
if ($hung) { throw 'layout test hung' }
if ($p.ExitCode -ne 0) { throw "layout test failed (exit $($p.ExitCode))" }
