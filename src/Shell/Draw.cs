using System.Collections.Generic;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TkoolLauncher
{
    /// <summary>스팀OS 느낌 그리기 도구 모음 (글자는 일본어도 잘 나오게 GDI TextRenderer 사용)</summary>
    static class Draw
    {
        public static int S(float v) => Theme.S(v);

        // 글꼴은 화면 배율이 바뀔 때만 새로 만듦
        public static Font Tiny, Small, Body, BodyBold, Label, H2, H1, Hero, Glyph, Menu;
        static float fontScale = -1;

        public static void EnsureFonts()
        {
            if (Math.Abs(fontScale - Theme.Scale) < 0.001f) return;
            fontScale = Theme.Scale;
            Tiny = Theme.Px(11); Small = Theme.Px(13); Body = Theme.Px(15); BodyBold = Theme.Px(15, true);
            Label = Theme.Px(12, true); H2 = Theme.Px(20, true); H1 = Theme.Px(26, true); Hero = Theme.Px(36, true);
            Glyph = Theme.Px(11, true); Menu = Theme.Px(17);
        }

        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        public const TextFormatFlags Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        public const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        public static void Text(G g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl = Left)
        {
            if (g.Gpu) { g.DrawText(s, f, r, c, fl); return; }
            TextRenderer.DrawText(g.Gdi, s ?? "", f, r, c, fl | TextFormatFlags.PreserveGraphicsClipping);   // 잘라내기 영역 지키기 (안 하면 목록 글자가 위 탭까지 튀어나옴)
        }

        public static void TextShadow(G g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl = Left)
        {
            var sr = r; sr.Offset(S(2), S(2));
            Text(g, s, f, sr, Color.FromArgb(10, 10, 10), fl);
            Text(g, s, f, r, c, fl);   // 잘라내기 영역 지키기 (안 하면 목록 글자가 위 탭까지 튀어나옴)
        }

        public static int Measure(G g, string s, Font f) =>
            g != null && g.Gpu ? g.MeasureWidth(s, f) :
            (g?.Gdi != null ? TextRenderer.MeasureText(g.Gdi, s ?? "", f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine)
                            : TextRenderer.MeasureText(s ?? "", f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine)).Width;

        /// <summary>줄바꿈 글의 높이</summary>
        public static int MeasureH(G g, string s, Font f, int width, TextFormatFlags fl) =>
            g != null && g.Gpu ? g.MeasureHeight(s, f, width, fl) :
            (g?.Gdi != null ? TextRenderer.MeasureText(g.Gdi, s ?? "", f, new Size(width, int.MaxValue), fl)
                            : TextRenderer.MeasureText(s ?? "", f, new Size(width, int.MaxValue), fl)).Height;

        public static void Fill(G g, Rectangle r, int radius, Color c)
        {
            if (radius <= 0) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); return; }
            g.FillRound(r, radius, c);
        }

        public static void Ring(G g, Rectangle r, int radius, Color c, float width) => g.DrawRound(r, radius, c, width);

        /// <summary>스팀덱처럼 포커스된 것 주위 흰 테두리 + 은은한 빛</summary>
        public static void FocusGlow(G g, Rectangle r, int radius)
        {
            for (int i = 3; i >= 1; i--)
            {
                var rr = Rectangle.Inflate(r, S(2 + i * 2), S(2 + i * 2));
                Ring(g, rr, radius + S(i * 2), Color.FromArgb(18 * i, 120, 190, 255), S(3));
            }
            Ring(g, Rectangle.Inflate(r, S(2), S(2)), radius + S(2), Theme.Focus, S(2.5f));
        }

        // 표지 그림: 화면 크기로 미리 줄여 둔 것(모서리 둥글게 포함)을 그대로 찍음 — 매 프레임 고품질 축소·잘라내기는 느림
        class Scaled { public Bitmap Bmp; public int W, H, Rad; }
        static readonly Dictionary<Image, List<Scaled>> scaled = new Dictionary<Image, List<Scaled>>();
        static int scaledCount;
        static long scaledPixels;   // 미리 줄여 둔 그림 전체 크기 — 너무 커지면 비움 (예전엔 400장까지 쌓여 메모리 100MB+)
        const long MaxPixels = 9_000_000;   // 약 36MB

        /// <summary>미리 줄여 둔 그림 전부 버리기 (게임 켤 때·알림 영역으로 갈 때)</summary>
        public static void ClearCache()
        {
            foreach (var l in scaled.Values) foreach (var v in l) v.Bmp.Dispose();
            scaled.Clear(); scaledCount = 0; scaledPixels = 0;
        }

        /// <summary>원본 그림을 버릴 때 그 그림으로 만든 것도 같이</summary>
        public static void Forget(Image img)
        {
            List<Scaled> l;
            if (img == null || !scaled.TryGetValue(img, out l)) return;
            foreach (var v in l) { scaledPixels -= (long)v.W * v.H; v.Bmp.Dispose(); scaledCount--; }
            scaled.Remove(img);
        }
        static int madeThisFrame; static long frameAt;

        public static void Image(G g, Image img, Rectangle r, int radius)
        {
            if (img == null || r.Width <= 0 || r.Height <= 0) return;
            if (g.Gpu) { g.DrawImageRound(img, r, radius); return; }   // 그래픽카드는 늘리기·둥글리기가 공짜라 미리 줄여 둘 필요 없음
            List<Scaled> list;
            scaled.TryGetValue(img, out list);
            Scaled sc = null;
            if (list != null)
            {
                sc = list.Find(x => x.W == r.Width && x.H == r.Height && x.Rad == radius);
                if (sc == null) sc = list.Find(x => x.Rad == radius && Math.Abs(x.W - r.Width) < r.Width / 4 && Math.Abs(x.H - r.Height) < r.Height / 4);
            }
            bool exact = sc != null && sc.W == r.Width && sc.H == r.Height;
            if (!exact)
            {
                long now = Environment.TickCount;
                if (now - frameAt > 12) { frameAt = now; madeThisFrame = 0; }
                // 크기가 조금만 다르면(커지는 애니메이션 중) 있던 걸 늘려 씀, 아니면 새로 만듦 (한 프레임에 몇 장까지만)
                bool close = sc != null;
                if (!close || madeThisFrame < 2)
                {
                    if (!close && madeThisFrame >= 6) { DirectImage(g, img, r, radius); return; }
                    madeThisFrame++;
                    sc = Make(img, r.Width, r.Height, radius, close ? sc : null);
                    exact = true;
                }
            }
            if (exact) g.DrawImageUnscaled(sc.Bmp, r.X, r.Y);
            else
            {
                var oi = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(sc.Bmp, r);
                g.InterpolationMode = oi;
            }
        }

        static Scaled Make(Image img, int w, int h, int radius, Scaled old)
        {
            var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (radius > 0)
                {
                    using (var tmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        using (var tg = Graphics.FromImage(tmp))
                        {
                            tg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            tg.PixelOffsetMode = PixelOffsetMode.Half;
                            tg.DrawImage(img, new Rectangle(0, 0, w, h));
                        }
                        using (var tb = new TextureBrush(tmp))
                        using (var path = Theme.Round(new Rectangle(0, 0, w, h), radius))
                            g.FillPath(tb, path);
                    }
                }
                else g.DrawImage(img, new Rectangle(0, 0, w, h));
            }
            if (scaledCount > 400 || scaledPixels > MaxPixels) { ClearCache(); old = null; }
            List<Scaled> list;
            if (!scaled.TryGetValue(img, out list)) scaled[img] = list = new List<Scaled>();
            if (old != null && list.Remove(old)) { scaledPixels -= (long)old.W * old.H; old.Bmp.Dispose(); scaledCount--; }   // 애니메이션 중간 크기는 바꿔 끼움
            else if (list.Count >= 3) { scaledPixels -= (long)list[0].W * list[0].H; list[0].Bmp.Dispose(); list.RemoveAt(0); scaledCount--; }
            var s = new Scaled { Bmp = b, W = w, H = h, Rad = radius };
            list.Add(s); scaledCount++; scaledPixels += (long)w * h;
            return s;
        }

        static void DirectImage(G g, Image img, Rectangle r, int radius)
        {
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.Bilinear;
            if (radius > 0)
            {
                using (var path = Theme.Round(r, radius))
                {
                    var clip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    g.DrawImage(img, r);
                    g.Clip = clip;
                }
            }
            else g.DrawImage(img, r);
            g.InterpolationMode = old;
        }

        /// <summary>패드 버튼 모양 (A/B/X/Y 동그라미, LB/RB, 보기·메뉴 버튼)</summary>
        public static int PadGlyph(G g, Pad b, int x, int cy)
        {
            int d = S(22);
            var light = Color.FromArgb(214, 218, 224);
            var dark = Color.FromArgb(20, 24, 30);
            if (b == Pad.A || b == Pad.B || b == Pad.X || b == Pad.Y)
            {
                var r = new Rectangle(x, cy - d / 2, d, d);
                using (var br = new SolidBrush(light)) g.FillEllipse(br, r);
                string t = b == Pad.A ? "A" : b == Pad.B ? "B" : b == Pad.X ? "X" : "Y";
                Text(g, t, Glyph, r, dark, Center);
                return d;
            }
            if (b == Pad.LB || b == Pad.RB)
            {
                var r = new Rectangle(x, cy - d / 2, S(30), d);
                Fill(g, r, S(6), light);
                Text(g, b == Pad.LB ? "LB" : "RB", Glyph, r, dark, Center);
                return r.Width;
            }
            if (b == Pad.Back || b == Pad.Start)
            {
                var r = new Rectangle(x, cy - d / 2, S(30), d);
                Fill(g, r, S(11), light);
                using (var pen = new Pen(dark, Math.Max(1f, S(1.6f))))
                {
                    int cx = r.X + r.Width / 2;
                    if (b == Pad.Start)
                    {
                        for (int i = -1; i <= 1; i++)
                            g.DrawLine(pen, cx - S(6), cy + i * S(4), cx + S(6), cy + i * S(4));
                    }
                    else
                    {
                        g.DrawRectangle(pen, cx - S(6), cy - S(5), S(8), S(7));
                        g.DrawRectangle(pen, cx - S(2), cy - S(2), S(8), S(7));
                    }
                }
                return r.Width;
            }
            return 0;
        }

        /// <summary>왼쪽 위 메뉴 아이콘 (줄 세 개)</summary>
        public static void Hamburger(G g, Rectangle r, Color c)
        {
            using (var pen = new Pen(c, S(2.2f)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                for (int i = -1; i <= 1; i++)
                    g.DrawLine(pen, cx - S(9), cy + i * S(6), cx + S(9), cy + i * S(6));
            }
        }

        public static void Battery(G g, int right, int cy, int percent, bool charging)
        {
            int w = S(24), h = S(12);
            var body = new Rectangle(right - w - S(3), cy - h / 2, w, h);
            using (var pen = new Pen(Theme.Text, S(1.4f))) g.DrawRectangle(pen, body);
            g.FillRectangle(Brushes.White, body.Right + 1, cy - S(3), S(2.5f), S(6));
            int fill = Math.Max(0, Math.Min(100, percent)) * (w - S(4)) / 100;
            var c = percent <= 15 && !charging ? Theme.Danger : charging ? Theme.PlayTop : Theme.Text;
            using (var b = new SolidBrush(c)) g.FillRectangle(b, body.X + S(2), body.Y + S(2), fill, h - S(4) + 1);
        }

        public static void Star(G g, Rectangle r, bool filled, Color c)
        {
            var pts = new PointF[10];
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f + r.Height * 0.04f;
            float ro = r.Width / 2f, ri = ro * 0.45f;
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rad = i % 2 == 0 ? ro : ri;
                pts[i] = new PointF(cx + (float)Math.Cos(a) * rad, cy + (float)Math.Sin(a) * rad);
            }
            if (filled) using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
            else using (var p = new Pen(c, S(2))) { p.LineJoin = LineJoin.Round; g.DrawPolygon(p, pts); }
        }

        public static void PlayTriangle(G g, Rectangle r, Color c)
        {
            var pts = new[]
            {
                new PointF(r.X + r.Width * 0.2f, r.Y),
                new PointF(r.Right, r.Y + r.Height / 2f),
                new PointF(r.X + r.Width * 0.2f, r.Bottom),
            };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }

        public static void Badge(G g, ref int x, int y, string text, Color c)
        {
            int w = Measure(g, text, Label) + S(14);
            var r = new Rectangle(x, y, w, S(22));
            Fill(g, r, S(4), c);
            Text(g, text, Label, r, Color.White, Center);
            x += w + S(6);
        }

        public static float Lerp(float a, float b, float t) => a + (b - a) * Math.Min(1f, t);
    }
}
