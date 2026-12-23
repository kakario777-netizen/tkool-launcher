using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SD = System.Drawing;
using SD2 = System.Drawing.Drawing2D;
using WF = System.Windows.Forms;
using W = System.Windows;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

namespace TkoolLauncher
{
    /// <summary>
    /// 그리기 판: 예전 GDI+(CPU) 그대로이거나, WPF(그래픽카드)로 그림.
    /// 화면 코드는 System.Drawing 모양 그대로 쓰고, 여기서 GPU 쪽으로 바꿔 그림.
    /// GPU 쪽 좌표는 화면 픽셀 → WPF 단위(DIP)로 바꿔서(k = 1/배율) 그림.
    /// </summary>
    public sealed class G
    {
        public readonly SD.Graphics Gdi;
        readonly WM.DrawingContext dc;
        readonly double k;
        readonly SD.Rectangle bounds;
        public bool Gpu => dc != null;

        public G(SD.Graphics g) { Gdi = g; }
        public G(WM.DrawingContext d, SD.Rectangle full, double pxToDip) { dc = d; bounds = full; k = pxToDip; }
        public static implicit operator G(SD.Graphics g) => new G(g);

        // ───── 그리기 설정 (GPU 쪽은 할 일 없음) ─────
        public SD2.SmoothingMode SmoothingMode { get => Gdi?.SmoothingMode ?? SD2.SmoothingMode.AntiAlias; set { if (Gdi != null) Gdi.SmoothingMode = value; } }
        public SD2.InterpolationMode InterpolationMode { get => Gdi?.InterpolationMode ?? SD2.InterpolationMode.Bilinear; set { if (Gdi != null) Gdi.InterpolationMode = value; } }
        public SD2.PixelOffsetMode PixelOffsetMode { get => Gdi?.PixelOffsetMode ?? SD2.PixelOffsetMode.Default; set { if (Gdi != null) Gdi.PixelOffsetMode = value; } }
        public SD2.CompositingMode CompositingMode { get => Gdi?.CompositingMode ?? SD2.CompositingMode.SourceOver; set { if (Gdi != null) Gdi.CompositingMode = value; } }

        // ───── 좌표 바꾸기 ─────
        W.Rect R(float x, float y, float w, float h) => new W.Rect(x * k, y * k, Math.Max(0, w) * k, Math.Max(0, h) * k);
        W.Rect R(SD.Rectangle r) => R(r.X, r.Y, r.Width, r.Height);
        W.Rect R(SD.RectangleF r) => R(r.X, r.Y, r.Width, r.Height);
        W.Point P(float x, float y) => new W.Point(x * k, y * k);

        // ───── 잘라내기 (GPU: 한 겹만 밀어 넣고 바꿀 때마다 빼고 다시) ─────
        sealed class ClipState { public WM.Geometry Geo; public SD.RectangleF Box; }
        ClipState clip;          // null = 잘라내기 없음
        bool clipPushed;

        void ApplyClip(ClipState c)
        {
            if (clipPushed) { dc.Pop(); clipPushed = false; }
            clip = c;
            if (c != null && c.Geo != null) { dc.PushClip(c.Geo); clipPushed = true; }
        }

        public object Clip
        {
            get { if (Gdi != null) return Gdi.Clip; return clip; }
            set
            {
                if (Gdi != null) { if (value is SD.Region rg) Gdi.Clip = rg; return; }
                ApplyClip(value as ClipState);
            }
        }

        public SD.RectangleF ClipBounds => Gdi != null ? Gdi.ClipBounds : (clip?.Box ?? new SD.RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height));

        WM.Geometry Intersect(WM.Geometry a, WM.Geometry b)
        {
            if (a == null) return b;
            var cg = new WM.CombinedGeometry(WM.GeometryCombineMode.Intersect, a, b); cg.Freeze(); return cg;
        }

        public void SetClip(SD.Rectangle r) => SetClip(r, SD2.CombineMode.Replace);
        public void SetClip(SD.Rectangle r, SD2.CombineMode mode)
        {
            if (Gdi != null) { Gdi.SetClip(r, mode); return; }
            var geo = new WM.RectangleGeometry(R(r)); geo.Freeze();
            var box = new SD.RectangleF(r.X, r.Y, r.Width, r.Height);
            if (mode == SD2.CombineMode.Intersect && clip != null) { box.Intersect(clip.Box); ApplyClip(new ClipState { Geo = Intersect(clip.Geo, geo), Box = box }); }
            else ApplyClip(new ClipState { Geo = geo, Box = box });
        }
        public void SetClip(SD2.GraphicsPath path, SD2.CombineMode mode)
        {
            if (Gdi != null) { Gdi.SetClip(path, mode); return; }
            var geo = Geo(path);
            var b = path.GetBounds();
            if (mode == SD2.CombineMode.Intersect && clip != null) { b.Intersect(clip.Box); ApplyClip(new ClipState { Geo = Intersect(clip.Geo, geo), Box = b }); }
            else ApplyClip(new ClipState { Geo = geo, Box = b });
        }
        public object Save() => Gdi != null ? (object)Gdi.Save() : clip;
        public void Restore(object st)
        {
            if (Gdi != null) { if (st is SD2.GraphicsState gs) Gdi.Restore(gs); return; }
            ApplyClip(st as ClipState);
        }
        /// <summary>한 장 다 그리고 나서 (GPU: 밀어 둔 잘라내기 빼기)</summary>
        public void End() { if (dc != null && clipPushed) { dc.Pop(); clipPushed = false; } }

        // ───── 색·붓·펜 ─────
        static readonly Dictionary<int, WM.SolidColorBrush> brushes = new Dictionary<int, WM.SolidColorBrush>();
        static WM.Color C(SD.Color c) => WM.Color.FromArgb(c.A, c.R, c.G, c.B);
        static WM.SolidColorBrush B(SD.Color c)
        {
            int key = c.ToArgb();
            WM.SolidColorBrush b;
            if (!brushes.TryGetValue(key, out b))
            {
                if (brushes.Count > 2000) brushes.Clear();
                b = new WM.SolidColorBrush(C(c)); b.Freeze(); brushes[key] = b;
            }
            return b;
        }
        static WM.Brush B(SD.Brush b)
        {
            if (b is SD.SolidBrush sb) return B(sb.Color);
            if (b is SD2.LinearGradientBrush lg && lg.LinearColors.Length >= 2)
            {
                // 각도를 알 수 없어 위→아래로 (화면 코드에선 FillGradient를 씀)
                var g = new WM.LinearGradientBrush(C(lg.LinearColors[0]), C(lg.LinearColors[1]), 90); g.Freeze(); return g;
            }
            return B(SD.Color.Gray);
        }
        WM.Pen Pn(SD.Pen p)
        {
            var pen = new WM.Pen(B(p.Color), Math.Max(0.5, p.Width) * k);
            if (p.StartCap == SD2.LineCap.Round) pen.StartLineCap = WM.PenLineCap.Round;
            if (p.EndCap == SD2.LineCap.Round) pen.EndLineCap = WM.PenLineCap.Round;
            if (p.LineJoin == SD2.LineJoin.Round) pen.LineJoin = WM.PenLineJoin.Round;
            pen.Freeze();
            return pen;
        }

        // ───── 모양 ─────
        public void Clear(SD.Color c)
        {
            if (Gdi != null) { Gdi.Clear(c); return; }
            dc.DrawRectangle(B(c), null, R(bounds));
        }
        public void FillRectangle(SD.Brush b, SD.Rectangle r) { if (Gdi != null) Gdi.FillRectangle(b, r); else dc.DrawRectangle(B(b), null, R(r)); }
        public void FillRectangle(SD.Brush b, SD.RectangleF r) { if (Gdi != null) Gdi.FillRectangle(b, r); else dc.DrawRectangle(B(b), null, R(r)); }
        public void FillRectangle(SD.Brush b, int x, int y, int w, int h) => FillRectangle(b, new SD.Rectangle(x, y, w, h));
        public void FillRectangle(SD.Brush b, float x, float y, float w, float h) => FillRectangle(b, new SD.RectangleF(x, y, w, h));
        public void DrawRectangle(SD.Pen p, SD.Rectangle r) { if (Gdi != null) Gdi.DrawRectangle(p, r); else dc.DrawRectangle(null, Pn(p), R(r)); }
        public void DrawRectangle(SD.Pen p, int x, int y, int w, int h) => DrawRectangle(p, new SD.Rectangle(x, y, w, h));
        public void DrawRectangle(SD.Pen p, float x, float y, float w, float h) { if (Gdi != null) Gdi.DrawRectangle(p, x, y, w, h); else dc.DrawRectangle(null, Pn(p), R(x, y, w, h)); }

        public void FillEllipse(SD.Brush b, SD.Rectangle r) => FillEllipse(b, r.X, r.Y, (float)r.Width, r.Height);
        public void FillEllipse(SD.Brush b, SD.RectangleF r) => FillEllipse(b, r.X, r.Y, r.Width, r.Height);
        public void FillEllipse(SD.Brush b, int x, int y, int w, int h) => FillEllipse(b, (float)x, y, w, h);
        public void FillEllipse(SD.Brush b, float x, float y, float w, float h)
        {
            if (Gdi != null) { Gdi.FillEllipse(b, x, y, w, h); return; }
            dc.DrawEllipse(B(b), null, P(x + w / 2, y + h / 2), w / 2 * k, h / 2 * k);
        }
        public void DrawEllipse(SD.Pen p, SD.Rectangle r) => DrawEllipse(p, r.X, r.Y, (float)r.Width, r.Height);
        public void DrawEllipse(SD.Pen p, SD.RectangleF r) => DrawEllipse(p, r.X, r.Y, r.Width, r.Height);
        public void DrawEllipse(SD.Pen p, int x, int y, int w, int h) => DrawEllipse(p, (float)x, y, w, h);
        public void DrawEllipse(SD.Pen p, float x, float y, float w, float h)
        {
            if (Gdi != null) { Gdi.DrawEllipse(p, x, y, w, h); return; }
            dc.DrawEllipse(null, Pn(p), P(x + w / 2, y + h / 2), w / 2 * k, h / 2 * k);
        }

        public void DrawLine(SD.Pen p, float x1, float y1, float x2, float y2)
        {
            if (Gdi != null) { Gdi.DrawLine(p, x1, y1, x2, y2); return; }
            dc.DrawLine(Pn(p), P(x1, y1), P(x2, y2));
        }
        public void DrawLine(SD.Pen p, int x1, int y1, int x2, int y2) => DrawLine(p, (float)x1, y1, x2, y2);
        public void DrawLine(SD.Pen p, SD.Point a, SD.Point b) => DrawLine(p, (float)a.X, a.Y, b.X, b.Y);
        public void DrawLine(SD.Pen p, SD.PointF a, SD.PointF b) => DrawLine(p, a.X, a.Y, b.X, b.Y);

        public void FillPath(SD.Brush b, SD2.GraphicsPath path) { if (Gdi != null) Gdi.FillPath(b, path); else dc.DrawGeometry(B(b), null, Geo(path)); }
        public void DrawPath(SD.Pen p, SD2.GraphicsPath path) { if (Gdi != null) Gdi.DrawPath(p, path); else dc.DrawGeometry(null, Pn(p), Geo(path)); }

        WM.Geometry Poly(SD.PointF[] pts, bool close, bool fill)
        {
            var sg = new WM.StreamGeometry();
            using (var ctx = sg.Open())
            {
                if (pts.Length > 0)
                {
                    ctx.BeginFigure(P(pts[0].X, pts[0].Y), fill, close);
                    for (int i = 1; i < pts.Length; i++) ctx.LineTo(P(pts[i].X, pts[i].Y), true, true);
                }
            }
            sg.Freeze();
            return sg;
        }
        static SD.PointF[] F(SD.Point[] p) { var r = new SD.PointF[p.Length]; for (int i = 0; i < p.Length; i++) r[i] = p[i]; return r; }
        public void FillPolygon(SD.Brush b, SD.PointF[] pts) { if (Gdi != null) Gdi.FillPolygon(b, pts); else dc.DrawGeometry(B(b), null, Poly(pts, true, true)); }
        public void FillPolygon(SD.Brush b, SD.Point[] pts) { if (Gdi != null) Gdi.FillPolygon(b, pts); else FillPolygon(b, F(pts)); }
        public void DrawPolygon(SD.Pen p, SD.PointF[] pts) { if (Gdi != null) Gdi.DrawPolygon(p, pts); else dc.DrawGeometry(null, Pn(p), Poly(pts, true, false)); }
        public void DrawPolygon(SD.Pen p, SD.Point[] pts) { if (Gdi != null) Gdi.DrawPolygon(p, pts); else DrawPolygon(p, F(pts)); }
        public void DrawLines(SD.Pen p, SD.PointF[] pts) { if (Gdi != null) Gdi.DrawLines(p, pts); else dc.DrawGeometry(null, Pn(p), Poly(pts, false, false)); }
        public void DrawLines(SD.Pen p, SD.Point[] pts) { if (Gdi != null) Gdi.DrawLines(p, pts); else DrawLines(p, F(pts)); }

        public void DrawArc(SD.Pen p, SD.Rectangle r, float start, float sweep) => DrawArc(p, r.X, r.Y, (float)r.Width, r.Height, start, sweep);
        public void DrawArc(SD.Pen p, SD.RectangleF r, float start, float sweep) => DrawArc(p, r.X, r.Y, r.Width, r.Height, start, sweep);
        public void DrawArc(SD.Pen p, float x, float y, float w, float h, float start, float sweep)
        {
            if (Gdi != null) { Gdi.DrawArc(p, x, y, w, h, start, sweep); return; }
            using (var gp = new SD2.GraphicsPath()) { gp.AddArc(x, y, w, h, start, sweep); dc.DrawGeometry(null, Pn(p), Geo(gp)); }
        }

        /// <summary>GDI 길(GraphicsPath)을 WPF 모양으로 — 점 종류(시작·선·곡선·닫기)를 그대로 옮김</summary>
        WM.Geometry Geo(SD2.GraphicsPath path)
        {
            var sg = new WM.StreamGeometry { FillRule = path.FillMode == SD2.FillMode.Winding ? WM.FillRule.Nonzero : WM.FillRule.EvenOdd };
            var pts = path.PathPoints; var types = path.PathTypes;
            int n = pts.Length;
            using (var ctx = sg.Open())
            {
                for (int i = 0; i < n; i++)
                {
                    int t = types[i] & 0x07;
                    if (t == 0)
                    {
                        // 이 도형이 닫혀 있는지 미리 봄 (StreamGeometry는 시작할 때 닫힘을 정함 — 안 그러면 테두리 한 변이 빠짐)
                        bool closed = false;
                        for (int j = i; j < n; j++) { if (j > i && (types[j] & 0x07) == 0) break; if ((types[j] & 0x80) != 0) { closed = true; break; } }
                        ctx.BeginFigure(P(pts[i].X, pts[i].Y), true, closed);
                    }
                    else if (t == 1) ctx.LineTo(P(pts[i].X, pts[i].Y), true, true);
                    else if (t == 3 && i + 2 < n)
                    {
                        ctx.BezierTo(P(pts[i].X, pts[i].Y), P(pts[i + 1].X, pts[i + 1].Y), P(pts[i + 2].X, pts[i + 2].Y), true, true);
                        i += 2;
                    }
                }
            }
            sg.Freeze();
            return sg;
        }

        // ───── 둥근 사각형·그라데이션 (화면 코드가 직접 부름) ─────
        public void FillRound(SD.Rectangle r, int radius, SD.Color c)
        {
            if (Gdi != null) { using (var path = Theme.Round(r, radius)) using (var b = new SD.SolidBrush(c)) Gdi.FillPath(b, path); return; }
            double rad = Math.Min(radius, Math.Min(r.Width, r.Height) / 2.0) * k;
            dc.DrawRoundedRectangle(B(c), null, R(r), rad, rad);
        }
        public void DrawRound(SD.Rectangle r, int radius, SD.Color c, float width)
        {
            if (Gdi != null) { using (var path = Theme.Round(r, radius)) using (var p = new SD.Pen(c, width)) Gdi.DrawPath(p, path); return; }
            double rad = Math.Min(radius, Math.Min(r.Width, r.Height) / 2.0) * k;
            var pen = new WM.Pen(B(c), width * k); pen.Freeze();
            dc.DrawRoundedRectangle(null, pen, R(r), rad, rad);
        }

        static WM.LinearGradientBrush Grad(SD.Color a, SD.Color b, float angle)
        {
            // GDI 각도(0=왼→오, 90=위→아래)를 상대 좌표 시작·끝점으로
            double rad = angle * Math.PI / 180;
            double dx = Math.Cos(rad), dy = Math.Sin(rad);
            var s = new W.Point(0.5 - dx / 2, 0.5 - dy / 2); var e = new W.Point(0.5 + dx / 2, 0.5 + dy / 2);
            var g = new WM.LinearGradientBrush(C(a), C(b), s, e); g.Freeze();
            return g;
        }
        public void FillGradient(SD.Rectangle r, SD.Color a, SD.Color b, float angle)
        {
            if (Gdi != null) { if (r.Width <= 0 || r.Height <= 0) return; using (var lg = new SD2.LinearGradientBrush(r, a, b, angle)) Gdi.FillRectangle(lg, r); return; }
            dc.DrawRectangle(Grad(a, b, angle), null, R(r));
        }
        public void FillGradient(SD2.GraphicsPath path, SD.Rectangle r, SD.Color a, SD.Color b, float angle)
        {
            if (Gdi != null) { if (r.Width <= 0 || r.Height <= 0) return; using (var lg = new SD2.LinearGradientBrush(r, a, b, angle)) Gdi.FillPath(lg, path); return; }
            dc.DrawGeometry(Grad(a, b, angle), null, Geo(path));
        }

        // ───── 그림 ─────
        static readonly ConditionalWeakTable<SD.Image, WM.ImageSource> imgs = new ConditionalWeakTable<SD.Image, WM.ImageSource>();

        /// <summary>GDI 그림을 GPU 그림으로 한 번만 바꿔 둠 (같은 그림이면 다시 안 바꿈)</summary>
        static WM.ImageSource Src(SD.Image img)
        {
            WM.ImageSource s;
            if (imgs.TryGetValue(img, out s)) return s;
            try
            {
                var bmp = img as SD.Bitmap;
                bool own = false;
                if (bmp == null) { bmp = new SD.Bitmap(img); own = true; }
                var rect = new SD.Rectangle(0, 0, bmp.Width, bmp.Height);
                var data = bmp.LockBits(rect, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    var bs = WMI.BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, WM.PixelFormats.Pbgra32, null, data.Scan0, data.Stride * bmp.Height, data.Stride);
                    bs.Freeze();
                    s = bs;
                }
                finally { bmp.UnlockBits(data); if (own) bmp.Dispose(); }
            }
            catch { return null; }
            try { imgs.Add(img, s); } catch { }
            return s;
        }

        public void DrawImage(SD.Image img, SD.Rectangle r) { if (Gdi != null) Gdi.DrawImage(img, r); else { var s = Src(img); if (s != null) dc.DrawImage(s, R(r)); } }
        public void DrawImage(SD.Image img, SD.RectangleF r) { if (Gdi != null) Gdi.DrawImage(img, r); else { var s = Src(img); if (s != null) dc.DrawImage(s, R(r)); } }
        public void DrawImage(SD.Image img, int x, int y, int w, int h) => DrawImage(img, new SD.Rectangle(x, y, w, h));
        public void DrawImage(SD.Image img, float x, float y, float w, float h) => DrawImage(img, new SD.RectangleF(x, y, w, h));
        public void DrawImage(SD.Image img, int x, int y) => DrawImage(img, new SD.Rectangle(x, y, img.Width, img.Height));
        public void DrawImageUnscaled(SD.Image img, int x, int y) { if (Gdi != null) Gdi.DrawImageUnscaled(img, x, y); else DrawImage(img, new SD.Rectangle(x, y, img.Width, img.Height)); }
        public void DrawImage(SD.Image img, SD.Rectangle dst, SD.Rectangle src, SD.GraphicsUnit u) => DrawImage(img, dst, new SD.RectangleF(src.X, src.Y, src.Width, src.Height), u);
        public void DrawImage(SD.Image img, SD.Rectangle dst, SD.RectangleF src, SD.GraphicsUnit u)
        {
            if (Gdi != null) { Gdi.DrawImage(img, dst, src, u); return; }
            var s = Src(img); if (s == null || src.Width <= 0 || src.Height <= 0) return;
            // 원본 일부(src)만 dst에: 잘라내기 안에서 그림 전체를 늘려 그림
            float sx = dst.Width / src.Width, sy = dst.Height / src.Height;
            var full = new SD.RectangleF(dst.X - src.X * sx, dst.Y - src.Y * sy, img.Width * sx, img.Height * sy);
            dc.PushClip(new WM.RectangleGeometry(R(dst)));
            dc.DrawImage(s, R(full));
            dc.Pop();
        }
        /// <summary>둥근 모서리 그림 (GPU에서는 미리 줄여 둘 필요 없음)</summary>
        public void DrawImageRound(SD.Image img, SD.Rectangle r, int radius)
        {
            var s = Src(img); if (s == null) return;
            if (radius > 0)
            {
                double rad = Math.Min(radius, Math.Min(r.Width, r.Height) / 2.0) * k;
                var geo = new WM.RectangleGeometry(R(r), rad, rad); geo.Freeze();
                dc.PushClip(geo); dc.DrawImage(s, R(r)); dc.Pop();
            }
            else dc.DrawImage(s, R(r));
        }

        // ───── 글자 ─────
        sealed class TextKey : IEquatable<TextKey>
        {
            public string S; public SD.Font F; public int C, W, H; public WF.TextFormatFlags Fl;
            public bool Equals(TextKey o) => o != null && o.S == S && ReferenceEquals(o.F, F) && o.C == C && o.W == W && o.H == H && o.Fl == Fl;
            public override bool Equals(object o) => Equals(o as TextKey);
            public override int GetHashCode() { unchecked { return ((S.GetHashCode() * 31 + F.GetHashCode()) * 31 + C) * 31 + W * 7 + H * 3 + (int)Fl; } }
        }
        static readonly Dictionary<TextKey, WM.FormattedText> texts = new Dictionary<TextKey, WM.FormattedText>();
        static readonly Dictionary<SD.Font, WM.Typeface> faces = new Dictionary<SD.Font, WM.Typeface>();
        static readonly WM.FontFamily family = new WM.FontFamily(Theme.FontName + ", Yu Gothic UI, Meiryo, Segoe UI, Segoe UI Symbol, Segoe UI Emoji");

        static WM.Typeface Face(SD.Font f)
        {
            WM.Typeface t;
            if (!faces.TryGetValue(f, out t))
            {
                t = new WM.Typeface(family, f.Italic ? W.FontStyles.Italic : W.FontStyles.Normal, f.Bold ? W.FontWeights.Bold : W.FontWeights.Normal, W.FontStretches.Normal);
                faces[f] = t;
            }
            return t;
        }
        double Em(SD.Font f) => (f.Unit == SD.GraphicsUnit.Pixel ? f.Size : f.SizeInPoints * 96f / 72f * Theme.Scale) * k;

        WM.FormattedText Ft(string s, SD.Font f, SD.Color c, int w, int h, WF.TextFormatFlags fl)
        {
            var key = new TextKey { S = s, F = f, C = c.ToArgb(), W = w, H = h, Fl = fl };
            WM.FormattedText ft;
            if (texts.TryGetValue(key, out ft)) return ft;
            if (texts.Count > 4000) texts.Clear();
#pragma warning disable 618
            ft = new WM.FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, W.FlowDirection.LeftToRight, Face(f), Math.Max(1, Em(f)), B(c));
#pragma warning restore 618
            bool wrap = (fl & WF.TextFormatFlags.WordBreak) != 0;
            bool ell = (fl & (WF.TextFormatFlags.EndEllipsis | WF.TextFormatFlags.WordEllipsis | WF.TextFormatFlags.PathEllipsis)) != 0;
            if (w > 0) ft.MaxTextWidth = Math.Max(1, w * k);
            if (wrap) { if (h > 0) ft.MaxTextHeight = Math.Max(1, h * k); }
            else ft.MaxLineCount = 1;
            ft.Trimming = ell ? W.TextTrimming.CharacterEllipsis : W.TextTrimming.None;
            if ((fl & WF.TextFormatFlags.HorizontalCenter) != 0) ft.TextAlignment = W.TextAlignment.Center;
            else if ((fl & WF.TextFormatFlags.Right) != 0) ft.TextAlignment = W.TextAlignment.Right;
            texts[key] = ft;
            return ft;
        }

        public void DrawText(string s, SD.Font f, SD.Rectangle r, SD.Color c, WF.TextFormatFlags fl)
        {
            if (string.IsNullOrEmpty(s) || r.Width <= 0) return;
            int pad = (fl & WF.TextFormatFlags.NoPadding) != 0 ? 0 : (int)Math.Round((f.Unit == SD.GraphicsUnit.Pixel ? f.Size : f.SizeInPoints * 96f / 72f * Theme.Scale) / 6f);
            var rr = new SD.Rectangle(r.X + pad, r.Y, Math.Max(1, r.Width - pad * 2), r.Height);
            var ft = Ft(s, f, c, rr.Width, rr.Height, fl);
            double y = rr.Y * k;
            if ((fl & WF.TextFormatFlags.VerticalCenter) != 0) y += (rr.Height * k - ft.Height) / 2;
            else if ((fl & WF.TextFormatFlags.Bottom) != 0) y += rr.Height * k - ft.Height;
            dc.DrawText(ft, new W.Point(rr.X * k, y));
        }

        /// <summary>글자 폭(픽셀) — GPU에서 그릴 땐 GPU 글자로 재야 칸이 안 어긋남</summary>
        public int MeasureWidth(string s, SD.Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            var ft = Ft(s, f, SD.Color.White, 0, 0, WF.TextFormatFlags.SingleLine | WF.TextFormatFlags.NoPadding);
            return (int)Math.Ceiling(ft.WidthIncludingTrailingWhitespace / k);
        }
        public int MeasureHeight(string s, SD.Font f, int width, WF.TextFormatFlags fl)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            var ft = Ft(s, f, SD.Color.White, width, 0, fl);
            return (int)Math.Ceiling(ft.Height / k);
        }

        /// <summary>창 크기·배율이 바뀌면 글자 캐시 비우기</summary>
        public static void ResetCaches() { texts.Clear(); }
    }
}
