// Visual 11 permanent aggressive-movement GPU stress benchmark (plan sections 12 and 13.2).
// Reuses GpuTest's hardware-only D3D11 harness (GTX 1650, exact cs_5_0 warp shader).
// No ReShade, game process, deployment or external package is required.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ptr = System.IntPtr;

class StressTest
{
    public static int Main(string[] args)
    {
        try { return GpuTest.RunStress(args); }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}

unsafe partial class GpuTest
{
    const int StressWidth = 1920, StressHeight = 1080;
    // Production backend flags from gtx/backend.cpp evaluate():
    //     flags = 2u | (hud ? 1u : 0u)
    // Bit 1 (2) is always set for edge protection; bit 0 (1) adds HUD composition.
    const uint StressEdgeProtect = 2u;
    const uint StressHudFlag = 1u;

    enum StressMode { Full, Subset, Smoke }

    struct StressCase
    {
        public string Mask, Pattern;
        public uint MaskW, MaskH;
        public bool Hud;
        public double YawDeg, VerticalPx;
        public int Direction;
    }

    struct StressStats
    {
        public double Median, P95, Min, Max, Mean;
        public int Samples;
    }

    class StressShader
    {
        public string Label, Path, Sha256;
        public StressMode Mode;
    }

    class StressRow
    {
        public string Label, CaseId, Mode;
        public StressCase Case;
        public int Warmup, Dispatches, Samples;
        public StressStats Stats;
        public double MedianTarget, P95Target;
    }

    static Ptr stressSceneView, stressCompositeView, stressOverlayView;
    static readonly Dictionary<string, Ptr[]> stressMasks = new Dictionary<string, Ptr[]>();
    static byte[] stressScenePixels, stressCompositePixels;

    // Yaw in degrees and additional vertical displacement in output pixels (plan section 13.2).
    static readonly double[,] StressMotions = new double[,] {
        {0,0}, {1,0}, {3,0}, {3,30}, {5,50}, {9,0}, {9,60}, {12,80}, {18,100}, {25,120}
    };
    static readonly string[] StressPatterns = new string[] {
        "weapon", "asymmetric", "diagonal", "disconnected", "large", "thin", "moving"
    };
    static readonly string[] StressReportNames = new string[] {
        "Scene only", "HUD + mask", "1 deg turn", "3 deg turn", "3 deg diagonal (30 px)",
        "9 deg turn", "9 deg diagonal (60 px)", "18 deg diagonal (100 px)", "25 deg diagonal (120 px)"
    };
    static readonly string[] StressReportIds = new string[] {
        "none|none|nohud|0/0|+",
        "1280x720|weapon|hud|0/0|+",
        "1280x720|weapon|hud|1/0|+",
        "1280x720|weapon|hud|3/0|+",
        "1280x720|weapon|hud|3/30|+",
        "1280x720|weapon|hud|9/0|+",
        "1280x720|weapon|hud|9/60|+",
        "1280x720|weapon|hud|18/100|+",
        "1280x720|weapon|hud|25/120|+"
    };

    // Normalised (0..1 across the 1920x1080 output) coverage shapes. The same
    // geometry is rasterised independently at 1920x1080 and 1280x720 mask sizes.
    static readonly float[] StressBody = new float[] {
        0.30f,1.00f, 0.33f,0.76f, 0.40f,0.64f, 0.56f,0.60f, 0.63f,0.70f, 0.61f,1.00f
    };
    static readonly float[] StressBarrel = new float[] {
        0.55f,0.645f, 0.86f,0.655f, 0.86f,0.705f, 0.55f,0.725f
    };
    static readonly float[] StressArm = new float[] {
        0.06f,1.00f, 0.14f,0.82f, 0.30f,0.74f, 0.34f,0.86f, 0.24f,1.00f
    };
    static readonly float[] StressWedge = new float[] {
        0.62f,1.00f, 0.90f,1.00f, 0.90f,0.60f
    };

    static void StressUsage()
    {
        Console.WriteLine("Usage: gtx\\test-stress.cmd [options] [alternate-warp.h ...]");
        Console.WriteLine();
        Console.WriteLine("Default: full 1920x1080 matrix for gtx\\warp.h, written to build\\stress-results.csv.");
        Console.WriteLine("Alternate warp.h paths run the representative comparison subset.");
        Console.WriteLine("  --main PATH          primary shader for the full matrix (default: gtx\\warp.h)");
        Console.WriteLine("  --v9 PATH            add an alternate shader labelled visual9 (subset)");
        Console.WriteLine("  --v10 PATH           add an alternate shader labelled visual10 (subset)");
        Console.WriteLine("  --shader [NAME=]PATH add an alternate shader (subset)");
        Console.WriteLine("  --label NAME         CSV label for gtx\\warp.h (default: current)");
        Console.WriteLine("  --full               run the full matrix for every shader");
        Console.WriteLine("  --subset             run only the comparison subset for every shader");
        Console.WriteLine("  --smoke              short 6-case smoke run for build/plumbing checks");
        Console.WriteLine("  --csv PATH           CSV output path (default: build\\stress-results.csv)");
        Console.WriteLine("  --samples N          GPU timestamp samples per case (default: 21; smoke: 5)");
        Console.WriteLine("  --dispatches N       dispatches per timed sample (default: 1, larger values measure batch averages)");
        Console.WriteLine("  --warmup N           warm-up dispatches per case (default: 3; smoke: 1)");
        Console.WriteLine("  --help               show this help");
        Console.WriteLine();
        Console.WriteLine("Example (current full matrix plus the Visual 9 and Visual 10 comparison subsets):");
        Console.WriteLine("  gtx\\test-stress.cmd --label beta1 ^");
        Console.WriteLine("    --v9 \"comparison\\v9\\warp.h\" ^");
        Console.WriteLine("    --v10 \"comparison\\v10\\warp.h\"");
    }

    static string StressNextArg(string[] args, ref int i, string option)
    {
        if (i + 1 >= args.Length) throw new ArgumentException("Missing value for " + option);
        return args[++i];
    }

    static int StressParsePositiveInt(string value, string option)
    {
        int n;
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 1)
            throw new ArgumentException(option + " expects a positive integer, got '" + value + "'");
        return n;
    }

    static int StressParseNonNegativeInt(string value, string option)
    {
        int n;
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 0)
            throw new ArgumentException(option + " expects a non-negative integer, got '" + value + "'");
        return n;
    }

    static string StressSanitizeLabel(string text)
    {
        StringBuilder sb = new StringBuilder();
        foreach (char ch in text) {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.') sb.Append(ch);
            else sb.Append('-');
        }
        string s = sb.ToString().Trim('-');
        return s.Length == 0 ? "shader" : s;
    }

    static string StressAutoLabel(string path)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetFileName(Path.GetDirectoryName(full));
        if (dir != null && dir.Equals("gtx", StringComparison.OrdinalIgnoreCase)) {
            string parent = Path.GetDirectoryName(Path.GetDirectoryName(full));
            if (parent != null) dir = Path.GetFileName(parent);
        }
        if (string.IsNullOrEmpty(dir)) dir = Path.GetFileNameWithoutExtension(full);
        return StressSanitizeLabel(dir);
    }

    static void StressAddShader(List<KeyValuePair<string, string>> list, string label, string path)
    {
        if (string.IsNullOrEmpty(path)) throw new ArgumentException("Empty shader path");
        if (!File.Exists(path)) throw new FileNotFoundException("Shader file not found: " + path, path);
        if (string.IsNullOrEmpty(label)) label = StressAutoLabel(path);
        foreach (KeyValuePair<string, string> kv in list)
            if (string.Equals(kv.Key, label, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Duplicate shader label '" + label + "'. Use distinct --shader name=path labels.");
        list.Add(new KeyValuePair<string, string>(label, path));
    }

    static string StressSha256(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream fs = File.OpenRead(path)) {
            byte[] hash = sha.ComputeHash(fs);
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    static StressShader StressMakeShader(string label, string path, StressMode mode)
    {
        StressShader s = new StressShader();
        s.Label = label;
        s.Mode = mode;
        s.Path = Path.GetFullPath(path);
        s.Sha256 = StressSha256(s.Path);
        return s;
    }

    static string StressModeName(StressMode mode)
    {
        return mode == StressMode.Full ? "full" : (mode == StressMode.Subset ? "subset" : "smoke");
    }

    static string StressF(double value, string format)
    {
        return value.ToString(format, CultureInfo.InvariantCulture);
    }

    static string StressCsvField(string value)
    {
        if (value == null) return "";
        if (value.IndexOfAny(new char[] { ',', '"', '\n', '\r' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    static string StressCaseId(StressCase c)
    {
        return c.Mask + "|" + (c.Pattern.Length == 0 ? "none" : c.Pattern) + "|" + (c.Hud ? "hud" : "nohud") + "|" +
            StressF(c.YawDeg, "0.#") + "/" + StressF(c.VerticalPx, "0.#") + "|" + (c.Direction > 0 ? "+" : "-");
    }

    static double StressMedianTarget(StressCase c)
    {
        if (c.Pattern.Length == 0 && !c.Hud) return 0.25;          // scene-only warp
        if (c.YawDeg >= 12) return 1.25;                           // 18 deg aggressive (and 25 deg)
        if (c.YawDeg >= 5) return 1.00;                            // 9 deg camera movement and 5 deg step
        if (c.YawDeg >= 3) return c.VerticalPx > 0 ? 0.85 : 0.60;  // 3 deg diagonal / typical HUD + mask
        return 0.60;                                               // typical HUD + mask
    }

    static double StressP95Target(StressCase c)
    {
        return (c.Hud && c.Pattern.Length != 0) ? 1.50 : double.NaN; // representative p95
    }

    static StressCase StressMakeCase(uint mw, uint mh, string pattern, bool hud, double yaw, double vert, int dir)
    {
        StressCase c = new StressCase();
        c.MaskW = mw;
        c.MaskH = mh;
        c.Mask = mw == 0 ? "none" : mw.ToString(CultureInfo.InvariantCulture) + "x" + mh.ToString(CultureInfo.InvariantCulture);
        c.Pattern = pattern == null ? "" : pattern;
        c.Hud = hud;
        c.YawDeg = yaw;
        c.VerticalPx = vert;
        c.Direction = dir;
        return c;
    }

    static void StressAddMotionMatrix(List<StressCase> list, uint mw, uint mh, string pattern, bool hud)
    {
        for (int m = 0; m < StressMotions.GetLength(0); ++m) {
            double yaw = StressMotions[m, 0], vert = StressMotions[m, 1];
            list.Add(StressMakeCase(mw, mh, pattern, hud, yaw, vert, 1));
            list.Add(StressMakeCase(mw, mh, pattern, hud, yaw, vert, -1));
        }
    }

    static List<StressCase> StressBuildCases(StressMode mode)
    {
        List<StressCase> list = new List<StressCase>();
        if (mode == StressMode.Full) {
            // 2 HUD modes x (20 no-mask + 2 resolutions x 7 coverage patterns x 20 motions) = 600 cases.
            foreach (bool hud in new bool[] { false, true }) {
                StressAddMotionMatrix(list, 0, 0, "", hud);
                foreach (string pattern in StressPatterns) {
                    StressAddMotionMatrix(list, 1920, 1080, pattern, hud);
                    StressAddMotionMatrix(list, 1280, 720, pattern, hud);
                }
            }
        } else if (mode == StressMode.Subset) {
            // Representative rows for the Visual 9 / Visual 10 / Visual 11 comparison tables.
            list.Add(StressMakeCase(0, 0, "", false, 0, 0, 1));
            list.Add(StressMakeCase(1280, 720, "weapon", true, 0, 0, 1));
            foreach (int dir in new int[] { -1, 1 }) {
                list.Add(StressMakeCase(1280, 720, "weapon", true, 1, 0, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 3, 0, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 3, 30, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 9, 0, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 9, 60, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 18, 100, dir));
                list.Add(StressMakeCase(1280, 720, "weapon", true, 25, 120, dir));
            }
            list.Add(StressMakeCase(1920, 1080, "weapon", true, 9, 60, 1));
            list.Add(StressMakeCase(1920, 1080, "asymmetric", true, 9, 60, 1));
            list.Add(StressMakeCase(1920, 1080, "diagonal", true, 9, 60, 1));
            list.Add(StressMakeCase(1280, 720, "disconnected", true, 9, 60, 1));
            list.Add(StressMakeCase(1280, 720, "large", true, 9, 60, 1));
            list.Add(StressMakeCase(1280, 720, "thin", true, 9, 60, 1));
            list.Add(StressMakeCase(1280, 720, "moving", true, 9, 60, 1));
            list.Add(StressMakeCase(0, 0, "", true, 9, 60, 1));
            list.Add(StressMakeCase(0, 0, "", false, 9, 60, 1));
        } else {
            // Short smoke set: no mask, 720p and full-res masks, HUD on/off, both directions.
            list.Add(StressMakeCase(0, 0, "", false, 0, 0, 1));
            list.Add(StressMakeCase(1280, 720, "weapon", true, 0, 0, 1));
            list.Add(StressMakeCase(1920, 1080, "weapon", false, 3, 30, 1));
            list.Add(StressMakeCase(1280, 720, "asymmetric", true, 3, 30, -1));
            list.Add(StressMakeCase(1280, 720, "thin", true, 9, 60, 1));
            list.Add(StressMakeCase(1280, 720, "large", true, 18, 100, -1));
        }
        return list;
    }

    // ----- Coverage patterns -------------------------------------------------

    static bool StressInPoly(float[] p, double x, double y)
    {
        bool inside = false;
        int n = p.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++) {
            double xi = p[i * 2], yi = p[i * 2 + 1], xj = p[j * 2], yj = p[j * 2 + 1];
            if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi))
                inside = !inside;
        }
        return inside;
    }

    static bool StressInBand(double x, double y, double x0, double y0, double x1, double y1, double halfWidth)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double t = ((x - x0) * dx + (y - y0) * dy) / (dx * dx + dy * dy);
        if (t < 0) t = 0; else if (t > 1) t = 1;
        double ex = x - (x0 + t * dx), ey = y - (y0 + t * dy);
        return ex * ex + ey * ey <= halfWidth * halfWidth;
    }

    static bool StressAsymmetric(double x, double y)
    {
        if (x < 0.05 || x > 0.87 || y < 0.55) return false;
        if (StressInPoly(StressBody, x, y)) return true;
        if (StressInPoly(StressArm, x, y)) return true;
        if (x >= 0.55 && x <= 0.87 && y >= 0.64 && y <= 0.73 && StressInPoly(StressBarrel, x, y)) return true;
        double sx = (x - 0.52) / 0.07, sy = (y - 0.585) / 0.028;
        return sx * sx + sy * sy <= 1.0;
    }

    static bool StressPatternContains(string pattern, double x, double y, double shift)
    {
        switch (pattern) {
        case "weapon":
            // Required representative weapon: horizontal 40%-60%, vertical 50%-100%.
            return x >= 0.40 && x <= 0.60 && y >= 0.50;
        case "asymmetric":
            return StressAsymmetric(x, y);
        case "moving":
            return StressAsymmetric(x - shift, y);
        case "diagonal":
            // Thick diagonal band across the screen plus a diagonal lower-right wedge.
            return StressInBand(x, y, 0.16, 1.02, 0.80, 0.18, 0.050) || StressInPoly(StressWedge, x, y);
        case "disconnected":
            if (x >= 0.44 && x <= 0.56 && y >= 0.40 && y <= 0.50) return true;   // scope block
            if (x >= 0.22 && x <= 0.32 && y >= 0.56 && y <= 0.66) return true;   // left attachment
            if (x >= 0.36 && x <= 0.64 && y >= 0.60 && y <= 0.78) return true;   // receiver
            if (StressInBand(x, y, 0.52, 0.80, 0.60, 1.03, 0.045)) return true; // slanted grip
            if (x >= 0.72 && x <= 0.82 && y >= 0.82) return true;               // right forearm piece
            if (x >= 0.285 && x <= 0.315 && y >= 0.63 && y <= 0.665) return true; // isolated tip
            return false;
        case "large":
            // Large foreground coverage, about 60% of the output.
            return x >= 0.06 && x <= 0.94 && y >= 0.32;
        case "thin":
            if (Math.Abs(x - 0.50) <= 0.005 && y >= 0.08) return true;            // ~19 px vertical strip
            if (y >= 0.26 && y <= 0.266 && x >= 0.30 && x <= 0.70) return true;   // ~6 px horizontal bar
            if (StressInBand(x, y, 0.64, 0.96, 0.90, 0.36, 0.004)) return true;  // ~8 px diagonal cable
            return false;
        default:
            throw new ArgumentException("Unknown mask pattern " + pattern);
        }
    }

    static Ptr[] StressMaskViews(StressCase c)
    {
        string key = c.Mask + ":" + c.Pattern;
        Ptr[] views;
        if (stressMasks.TryGetValue(key, out views)) return views;
        int phases = c.Pattern == "moving" ? 3 : 1;
        views = new Ptr[phases];
        int mw = (int)c.MaskW, mh = (int)c.MaskH;
        for (int phase = 0; phase < phases; ++phase) {
            double shift = phases > 1 ? (phase - 1) * 0.05 : 0.0;
            byte[] mask = new byte[mw * mh];
            for (int y = 0; y < mh; ++y) {
                double ny = (y + 0.5) / mh;
                for (int x = 0; x < mw; ++x) {
                    double nx = (x + 0.5) / mw;
                    if (StressPatternContains(c.Pattern, nx, ny, shift)) mask[y * mw + x] = 255;
                }
            }
            views[phase] = Input(c.MaskW, c.MaskH, mask, true);
        }
        stressMasks[key] = views;
        return views;
    }

    // ----- Inputs and bindings ----------------------------------------------

    static void StressHudRect(byte[] composite, byte[] overlay, int x0, int y0, int x1, int y1, int alpha, byte r, byte g, byte b)
    {
        for (int y = y0; y < y1; ++y) {
            for (int x = x0; x < x1; ++x) {
                int i = (y * StressWidth + x) * 4;
                composite[i]     = (byte)((stressScenePixels[i]     * (255 - alpha) + r * alpha) / 255);
                composite[i + 1] = (byte)((stressScenePixels[i + 1] * (255 - alpha) + g * alpha) / 255);
                composite[i + 2] = (byte)((stressScenePixels[i + 2] * (255 - alpha) + b * alpha) / 255);
                composite[i + 3] = 255;
                overlay[i] = r; overlay[i + 1] = g; overlay[i + 2] = b; overlay[i + 3] = (byte)alpha;
            }
        }
    }

    static void StressInit()
    {
        w = StressWidth;
        h = StressHeight;
        int n = StressWidth * StressHeight * 4;
        stressScenePixels = new byte[n];
        stressCompositePixels = new byte[n];
        byte[] overlay = new byte[n];
        for (int y = 0; y < StressHeight; ++y) {
            for (int x = 0; x < StressWidth; ++x) {
                int i = (y * StressWidth + x) * 4;
                stressScenePixels[i]     = (byte)(x * 255 / (StressWidth - 1));
                stressScenePixels[i + 1] = (byte)(y * 255 / (StressHeight - 1));
                stressScenePixels[i + 2] = (byte)((((x / 48) + (y / 48)) & 1) == 0 ? 200 : 70);
                stressScenePixels[i + 3] = 255;
            }
        }
        System.Buffer.BlockCopy(stressScenePixels, 0, stressCompositePixels, 0, n);
        // Representative HUD: translucent minimap, opaque borders, health/stamina bars,
        // objective strokes and a small centre reticle.
        StressHudRect(stressCompositePixels, overlay, 40, 40, 300, 300, 170, 20, 60, 120);
        StressHudRect(stressCompositePixels, overlay, 40, 40, 300, 48, 255, 240, 200, 40);
        StressHudRect(stressCompositePixels, overlay, 40, 292, 300, 300, 255, 240, 200, 40);
        StressHudRect(stressCompositePixels, overlay, 40, 48, 48, 292, 255, 240, 200, 40);
        StressHudRect(stressCompositePixels, overlay, 292, 48, 300, 292, 255, 240, 200, 40);
        StressHudRect(stressCompositePixels, overlay, 60, 1020, 460, 1048, 235, 220, 40, 50);
        StressHudRect(stressCompositePixels, overlay, 60, 1000, 380, 1014, 200, 60, 220, 120);
        for (int row = 0; row < 4; ++row) {
            int y = 64 + row * 28;
            StressHudRect(stressCompositePixels, overlay, 1450, y, 1450 + 260 - row * 37, y + 10, 230, 250, 220, 80);
            StressHudRect(stressCompositePixels, overlay, 1465, y + 12, 1465 + 140, y + 18, 150, 250, 220, 80);
        }
        StressHudRect(stressCompositePixels, overlay, 956, 536, 964, 544, 190, 255, 255, 255);
        StressHudRect(stressCompositePixels, overlay, 940, 538, 956, 542, 150, 255, 255, 255);
        StressHudRect(stressCompositePixels, overlay, 964, 538, 980, 542, 150, 255, 255, 255);

        stressSceneView = Input(StressWidth, StressHeight, stressScenePixels);
        stressCompositeView = Input(StressWidth, StressHeight, stressCompositePixels);
        stressOverlayView = Input(StressWidth, StressHeight, overlay);
        output = Texture(StressWidth, StressHeight, 128, null);
        staging = Texture(StressWidth, StressHeight, 0, null);
        Ptr uav;
        Check(Fn<CreateView>(dev, 8)(dev, output, Ptr.Zero, out uav));
        Fn<SetUav>(ctx, 68)(ctx, 0, 1, &uav, Ptr.Zero);
    }

    // Same matrix layout as GpuTest.Params: yaw rotation plus screen-pixel shift.
    static void StressParams(StressCase c)
    {
        double yaw = c.Direction * c.YawDeg * Math.PI / 180.0;
        double dy = c.Direction * c.VerticalPx;
        float cf = (float)Math.Cos(yaw), sf = (float)Math.Sin(yaw);
        float* m = stackalloc float[16];
        m[0] = cf; m[1] = 0; m[2] = 0; m[3] = -sf;
        m[4] = 0; m[5] = 1; m[6] = 0; m[7] = 0;
        m[8] = 0; m[9] = 0; m[10] = 1; m[11] = 0;
        m[12] = sf; m[13] = (float)(-2.0 * dy / StressHeight); m[14] = 0; m[15] = cf;
        Fn<Update>(ctx, 48)(ctx, matrix, 0, Ptr.Zero, m, 0, 0);
        // Exact production backend flags: edge protection (2) always, HUD (1) optional.
        uint flags = StressEdgeProtect | (c.Hud ? StressHudFlag : 0u);
        uint* cfg = stackalloc uint[8];
        cfg[0] = StressWidth; cfg[1] = StressHeight; cfg[2] = c.MaskW; cfg[3] = c.MaskH;
        cfg[4] = 0; cfg[5] = flags; cfg[6] = 0; cfg[7] = 0;
        Fn<Update>(ctx, 48)(ctx, settings, 0, Ptr.Zero, cfg, 0, 0);
    }

    static void StressBind(StressCase c, Ptr[] maskViews)
    {
        Ptr* views = stackalloc Ptr[4];
        views[0] = stressSceneView;
        // backend.cpp binds colour for composite/overlay when HUD composition is off,
        // and binds colour for the mask slot when masking is off.
        views[1] = c.Hud ? stressCompositeView : stressSceneView;
        views[2] = c.Hud ? stressOverlayView : stressSceneView;
        views[3] = maskViews == null ? stressSceneView : maskViews[0];
        Fn<Set>(ctx, 67)(ctx, 0, 4, views);
        StressParams(c);
    }

    static void StressDispatch(Ptr[] maskViews, int index)
    {
        if (maskViews != null && maskViews.Length > 1) {
            // Moving foreground: cycle the shifted mask phases between dispatches.
            Ptr view = maskViews[index % maskViews.Length];
            Fn<Set>(ctx, 67)(ctx, 3, 1, &view);
        }
        dispatch(ctx, (uint)((StressWidth + 7) / 8), (uint)((StressHeight + 7) / 8), 1);
    }

    static void StressWait(Ptr query, void* data, uint bytes)
    {
        Stopwatch time = Stopwatch.StartNew();
        Read read = Fn<Read>(ctx, 29);
        int hr, spins = 0;
        for (;;) {
            hr = read(ctx, query, data, bytes, 0);
            if (hr != 1) break;
            if (time.ElapsedMilliseconds > 10000) throw new TimeoutException("GPU timestamp query timeout");
            if (++spins < 4000) System.Threading.Thread.SpinWait(32);
            else System.Threading.Thread.Sleep(0);
        }
        Check(hr);
    }

    static double[] StressMeasure(Ptr[] maskViews, int warmup, int samples, int dispatches)
    {
        Ptr clock = Query(3);
        Ptr start = Query(2);
        Ptr end = Query(2);
        Mark begin = Fn<Mark>(ctx, 27);
        Mark finish = Fn<Mark>(ctx, 28);
        // Warm-up dispatches followed by a flush so every timed sample starts from idle.
        begin(ctx, clock); finish(ctx, start);
        for (int i = 0; i < warmup; ++i) StressDispatch(maskViews, i);
        finish(ctx, end); finish(ctx, clock);
        Clock warmClock; ulong w0, w1;
        StressWait(clock, &warmClock, (uint)sizeof(Clock));
        StressWait(start, &w0, 8);
        StressWait(end, &w1, 8);
        if (warmClock.disjoint != 0) throw new Exception("Disjoint GPU timestamps during warm-up");

        double[] ms = new double[samples];
        for (int s = 0; s < samples; ++s) {
            begin(ctx, clock); finish(ctx, start);
            for (int j = 0; j < dispatches; ++j) StressDispatch(maskViews, s * dispatches + j);
            finish(ctx, end); finish(ctx, clock);
            Clock freq; ulong t0, t1;
            StressWait(clock, &freq, (uint)sizeof(Clock));
            StressWait(start, &t0, 8);
            StressWait(end, &t1, 8);
            if (freq.disjoint != 0 || freq.hz == 0 || t1 <= t0)
                throw new Exception("Invalid GPU timestamps (disjoint=" + freq.disjoint + ", hz=" + freq.hz +
                    ", t0=" + t0 + ", t1=" + t1 + ")");
            ms[s] = (t1 - t0) * 1000.0 / freq.hz / dispatches;
        }
        Marshal.Release(clock);
        Marshal.Release(start);
        Marshal.Release(end);
        return ms;
    }

    static double StressPercentile(double[] sorted, double percent)
    {
        double pos = percent / 100.0 * (sorted.Length - 1);
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        if (lo == hi) return sorted[lo];
        double f = pos - lo;
        return sorted[lo] * (1.0 - f) + sorted[hi] * f;
    }

    static StressStats StressStatsOf(double[] samples)
    {
        double[] sorted = (double[])samples.Clone();
        Array.Sort(sorted);
        StressStats r = new StressStats();
        r.Samples = sorted.Length;
        r.Median = StressPercentile(sorted, 50.0);
        r.P95 = StressPercentile(sorted, 95.0);
        r.Min = sorted[0];
        r.Max = sorted[sorted.Length - 1];
        double sum = 0;
        for (int i = 0; i < sorted.Length; ++i) sum += sorted[i];
        r.Mean = sum / sorted.Length;
        return r;
    }

    // Zero-motion identity check: proves the bound shader really executed and wrote
    // the expected pixels before any timing is recorded.
    static void StressCheckIdentity(StressCase c, string label)
    {
        Ptr[] maskViews = c.Pattern.Length == 0 ? null : StressMaskViews(c);
        StressBind(c, maskViews);
        for (int i = 0; i < 3; ++i) StressDispatch(maskViews, i);
        Fn<Copy>(ctx, 47)(ctx, staging, output);
        Mapped read;
        Check(Fn<Map>(ctx, 14)(ctx, staging, 0, 1, 0, &read));
        byte[] expected = c.Hud ? stressCompositePixels : stressScenePixels;
        int bad = 0;
        string first = "";
        for (int y = 0; y < StressHeight; y += 3) {
            for (int x = 0; x < StressWidth; x += 3) {
                int i = (y * StressWidth + x) * 4;
                byte* p = read.data + y * read.pitch + x * 4;
                int dr = Math.Abs(p[0] - expected[i]);
                int dg = Math.Abs(p[1] - expected[i + 1]);
                int db = Math.Abs(p[2] - expected[i + 2]);
                if (dr > 1 || dg > 1 || db > 1 || p[3] != 255) {
                    if (bad == 0)
                        first = string.Format(CultureInfo.InvariantCulture,
                            "pixel ({0},{1}) expected {2},{3},{4},255 got {5},{6},{7},{8}",
                            x, y, expected[i], expected[i + 1], expected[i + 2], p[0], p[1], p[2], p[3]);
                    ++bad;
                }
            }
        }
        Fn<Unmap>(ctx, 15)(ctx, staging, 0);
        if (bad != 0)
            throw new Exception("Zero-motion identity check failed for " + label + " (" + bad + " samples): " + first);
    }

    // ----- CSV and reporting ------------------------------------------------

    static void StressCsvHeader(StreamWriter sw)
    {
        sw.WriteLine("shader,shader_path,shader_sha256,mode,case_id,mask,pattern,hud,yaw_deg,vertical_px,direction," +
            "warmup_dispatches,dispatches_per_sample,samples,median_ms,p95_ms,min_ms,max_ms,mean_ms," +
            "target_median_ms,median_target_met,target_p95_ms,p95_target_met");
    }

    static void StressCsvRow(StreamWriter sw, StressShader s, StressRow r)
    {
        StressCase c = r.Case;
        StressStats st = r.Stats;
        string[] f = new string[] {
            StressCsvField(s.Label), StressCsvField(s.Path), s.Sha256, r.Mode, StressCsvField(r.CaseId),
            c.Mask, c.Pattern.Length == 0 ? "none" : c.Pattern, c.Hud ? "on" : "off",
            StressF(c.YawDeg, "0.#"), StressF(c.VerticalPx, "0.#"), c.Direction > 0 ? "+" : "-",
            r.Warmup.ToString(CultureInfo.InvariantCulture), r.Dispatches.ToString(CultureInfo.InvariantCulture),
            r.Samples.ToString(CultureInfo.InvariantCulture),
            StressF(st.Median, "F4"), StressF(st.P95, "F4"), StressF(st.Min, "F4"), StressF(st.Max, "F4"), StressF(st.Mean, "F4"),
            StressF(r.MedianTarget, "F2"), st.Median <= r.MedianTarget ? "yes" : "no",
            double.IsNaN(r.P95Target) ? "" : StressF(r.P95Target, "F2"),
            double.IsNaN(r.P95Target) ? "" : (st.P95 <= r.P95Target ? "yes" : "no")
        };
        sw.WriteLine(string.Join(",", f));
    }

    static void StressSummary(StressShader s, List<StressRow> rows)
    {
        Console.WriteLine();
        Console.WriteLine("Summary for {0} ({1}) [{2}]:", s.Label, s.Path, StressModeName(s.Mode));
        Console.WriteLine("{0,-28} {1,10} {2,10} {3,8} {4,4} {5,8} {6,4}", "Case", "median ms", "p95 ms", "med tgt", "ok", "p95 tgt", "ok");
        for (int k = 0; k < StressReportIds.Length; ++k) {
            StressRow hit = null;
            foreach (StressRow r in rows) if (r.CaseId == StressReportIds[k]) { hit = r; break; }
            if (hit == null) continue;
            Console.WriteLine("{0,-28} {1,10:F4} {2,10:F4} {3,8:F2} {4,4} {5,8} {6,4}",
                StressReportNames[k], hit.Stats.Median, hit.Stats.P95, hit.MedianTarget,
                hit.Stats.Median <= hit.MedianTarget ? "yes" : "NO",
                double.IsNaN(hit.P95Target) ? "-" : StressF(hit.P95Target, "F2"),
                double.IsNaN(hit.P95Target) ? "-" : (hit.Stats.P95 <= hit.P95Target ? "yes" : "NO"));
        }
        int medOk = 0, p95Total = 0, p95Ok = 0;
        List<StressRow> misses = new List<StressRow>();
        foreach (StressRow r in rows) {
            if (r.Stats.Median <= r.MedianTarget) ++medOk; else misses.Add(r);
            if (!double.IsNaN(r.P95Target)) {
                ++p95Total;
                if (r.Stats.P95 <= r.P95Target) ++p95Ok;
            }
        }
        Console.WriteLine("Median targets met: {0}/{1} cases. HUD+mask p95 <= 1.50 ms: {2}/{3} cases.",
            medOk, rows.Count, p95Ok, p95Total);
        if (misses.Count > 0) {
            Console.WriteLine("Median target misses: {0}", misses.Count);
            if (s.Mode == StressMode.Full) {
                int shown = Math.Min(misses.Count, 20);
                for (int i = 0; i < shown; ++i) {
                    StressRow r = misses[i];
                    Console.WriteLine("  {0}: median {1:F4} ms > {2:F2} ms (p95 {3:F4} ms)",
                        r.CaseId, r.Stats.Median, r.MedianTarget, r.Stats.P95);
                }
                if (misses.Count > shown) Console.WriteLine("  ... {0} more in CSV", misses.Count - shown);
            }
        }
    }

    // ----- Entry point ------------------------------------------------------

    public static int RunStress(string[] args)
    {
        bool smoke = false;
        bool? forceFull = null;
        string csvPath = Path.Combine("build", "stress-results.csv");
        string mainLabel = "current";
        string mainPath = Path.Combine("gtx", "warp.h");
        List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
        int warmup = -1, samples = -1, dispatches = -1;
        for (int i = 0; i < args.Length; ++i) {
            string a = args[i];
            if (a == "--help" || a == "-h" || a == "/?") { StressUsage(); return 0; }
            else if (a == "--smoke") smoke = true;
            else if (a == "--full") forceFull = true;
            else if (a == "--subset") forceFull = false;
            else if (a == "--csv") csvPath = StressNextArg(args, ref i, a);
            else if (a == "--label") mainLabel = StressNextArg(args, ref i, a);
            else if (a == "--main") mainPath = StressNextArg(args, ref i, a);
            else if (a == "--v9") StressAddShader(extra, "visual9", StressNextArg(args, ref i, a));
            else if (a == "--v10") StressAddShader(extra, "visual10", StressNextArg(args, ref i, a));
            else if (a == "--shader") {
                string v = StressNextArg(args, ref i, a);
                int eq = v.IndexOf('='), colon = v.IndexOf(':');
                if (eq > 0 && (colon < 0 || eq < colon)) StressAddShader(extra, v.Substring(0, eq), v.Substring(eq + 1));
                else StressAddShader(extra, null, v);
            }
            else if (a == "--samples") samples = StressParsePositiveInt(StressNextArg(args, ref i, a), a);
            else if (a == "--dispatches") dispatches = StressParsePositiveInt(StressNextArg(args, ref i, a), a);
            else if (a == "--warmup") warmup = StressParseNonNegativeInt(StressNextArg(args, ref i, a), a);
            else if (a.StartsWith("--")) throw new ArgumentException("Unknown option " + a + " (use --help)");
            else StressAddShader(extra, null, a);
        }
        if (string.IsNullOrEmpty(mainLabel)) throw new ArgumentException("--label must not be empty");
        if (samples < 0) samples = smoke ? 5 : 21;
        if (dispatches < 0) dispatches = 1;
        if (warmup < 0) warmup = smoke ? 1 : 3;
        if (samples < 2) throw new ArgumentException("--samples must be at least 2");
        if (!File.Exists(mainPath))
            throw new FileNotFoundException("Main shader not found: " + Path.GetFullPath(mainPath), mainPath);
        foreach (KeyValuePair<string, string> kv in extra)
            if (string.Equals(kv.Key, mainLabel, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Alternate shader label '" + kv.Key + "' collides with the main label. Use --label to rename the main shader.");

        StressMode mainMode, altMode;
        if (smoke) { mainMode = altMode = StressMode.Smoke; }
        else if (forceFull.HasValue) { mainMode = altMode = forceFull.Value ? StressMode.Full : StressMode.Subset; }
        else { mainMode = StressMode.Full; altMode = StressMode.Subset; }

        List<StressShader> shaders = new List<StressShader>();
        shaders.Add(StressMakeShader(mainLabel, mainPath, mainMode));
        foreach (KeyValuePair<string, string> kv in extra) shaders.Add(StressMakeShader(kv.Key, kv.Value, altMode));

        Console.WriteLine("Visual 11 aggressive-movement GPU stress benchmark (plan sections 12 and 13.2)");
        Console.WriteLine("Timing: GPU timestamps; warm-up, then {0} samples x {1} dispatches per case.", samples, dispatches);
        Console.WriteLine("median/p95 are linear-interpolated order statistics of the per-sample GPU ms.");
        if (dispatches > 1) Console.WriteLine("Batch averages only. Do not use this p95 for release gating.");
        Console.WriteLine("Production backend settings: flags = 2 | (hud ? 1 : 0), farDepth 0, 1920x1080 RGBA8 output.");
        Start(mainPath);
        StressInit();

        string csvFull = Path.GetFullPath(csvPath);
        string csvDir = Path.GetDirectoryName(csvFull);
        if (!string.IsNullOrEmpty(csvDir) && !Directory.Exists(csvDir)) Directory.CreateDirectory(csvDir);
        int totalRows = 0;
        using (StreamWriter csv = new StreamWriter(csvFull, false, new UTF8Encoding(false))) {
            StressCsvHeader(csv);
            csv.Flush();
            for (int si = 0; si < shaders.Count; ++si) {
                StressShader s = shaders[si];
                if (si > 0) {
                    Console.WriteLine();
                    Console.WriteLine("Loading shader {0}: {1}", s.Label, s.Path);
                    LoadShader(s.Path);
                }
                // Both HUD modes must reproduce the identity image before timing.
                StressCheckIdentity(StressMakeCase(1280, 720, "weapon", true, 0, 0, 1), s.Label + " (HUD on)");
                StressCheckIdentity(StressMakeCase(1280, 720, "weapon", false, 0, 0, 1), s.Label + " (HUD off)");
                List<StressCase> cases = StressBuildCases(s.Mode);
                Console.WriteLine();
                Console.WriteLine("Shader {0} [{1}] sha256 {2}: {3} cases, mode {4}, warmup {5}, samples {6}, dispatches/sample {7}.",
                    s.Label, s.Path, s.Sha256, cases.Count, StressModeName(s.Mode), warmup, samples, dispatches);
                List<StressRow> rows = new List<StressRow>();
                int done = 0;
                foreach (StressCase c in cases) {
                    Ptr[] mv = c.MaskW != 0 ? StressMaskViews(c) : null;
                    StressBind(c, mv);
                    StressStats st = StressStatsOf(StressMeasure(mv, warmup, samples, dispatches));
                    StressRow row = new StressRow();
                    row.Label = s.Label;
                    row.Case = c;
                    row.CaseId = StressCaseId(c);
                    row.Mode = StressModeName(s.Mode);
                    row.Warmup = warmup;
                    row.Dispatches = dispatches;
                    row.Samples = samples;
                    row.Stats = st;
                    row.MedianTarget = StressMedianTarget(c);
                    row.P95Target = StressP95Target(c);
                    rows.Add(row);
                    StressCsvRow(csv, s, row);
                    ++done;
                    ++totalRows;
                    Console.WriteLine("[{0,3}/{1}] {2,-10} mask={3,-9} {4,-12} hud={5,-3} yaw={6,4:F1} vert={7,3:F0} dir={8} median={9,8:F4} ms p95={10,8:F4} ms",
                        done, cases.Count, s.Label, c.Mask, c.Pattern.Length == 0 ? "none" : c.Pattern, c.Hud ? "on" : "off",
                        c.YawDeg, c.VerticalPx, c.Direction > 0 ? "+" : "-", st.Median, st.P95);
                }
                csv.Flush();
                StressSummary(s, rows);
            }
        }
        Console.WriteLine();
        Console.WriteLine("CSV written: {0} ({1} rows)", csvFull, totalRows);
        return 0;
    }
}
