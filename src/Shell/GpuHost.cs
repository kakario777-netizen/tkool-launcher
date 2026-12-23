using System;
using System.Windows.Forms;
using SD = System.Drawing;
using W = System.Windows;
using WM = System.Windows.Media;
using WI = System.Windows.Input;

namespace TkoolLauncher
{
    /// <summary>
    /// 런처 화면 전체를 그래픽카드(WPF)로 그리는 판. ShellForm 위에 꽉 차게 깔리고,
    /// 그릴 때 ShellForm.PaintAll을 GPU용 G로 부름. 터치·마우스는 ShellForm으로 그대로 넘김.
    /// </summary>
    sealed class GpuCanvas : W.FrameworkElement
    {
        readonly ShellForm shell;
        double k = 1;   // 화면 픽셀 → WPF 단위

        public GpuCanvas(ShellForm s)
        {
            shell = s;
            Focusable = false;
            WM.TextOptions.SetTextFormattingMode(this, WM.TextFormattingMode.Display);
            WM.TextOptions.SetTextRenderingMode(this, WM.TextRenderingMode.ClearType);
            WM.RenderOptions.SetBitmapScalingMode(this, WM.BitmapScalingMode.HighQuality);
            MouseDown += (o, e) => { CaptureMouse(); Fwd(0, e.GetPosition(this), e.ChangedButton, 0); e.Handled = true; };
            MouseMove += (o, e) => Fwd(1, e.GetPosition(this), WI.MouseButton.Left, 0);
            MouseUp += (o, e) => { Fwd(2, e.GetPosition(this), e.ChangedButton, 0); ReleaseMouseCapture(); e.Handled = true; };
            MouseWheel += (o, e) => { Fwd(3, e.GetPosition(this), WI.MouseButton.Left, e.Delta); e.Handled = true; };
        }

        void Fwd(int kind, W.Point p, WI.MouseButton b, int delta)
        {
            var btn = b == WI.MouseButton.Right ? MouseButtons.Right : b == WI.MouseButton.Middle ? MouseButtons.Middle : MouseButtons.Left;
            try { shell.ForwardMouse(kind, (int)Math.Round(p.X / k), (int)Math.Round(p.Y / k), btn, delta); }
            catch (Exception ex) { Log.Error("GPU 화면 입력", ex); }
        }

        protected override void OnRender(WM.DrawingContext dc)
        {
            try
            {
                var dpi = WM.VisualTreeHelper.GetDpi(this);
                k = dpi.DpiScaleX > 0 ? 1.0 / dpi.DpiScaleX : 1.0;
            }
            catch { k = 1.0 / Math.Max(0.5, Theme.Scale); }
            shell.PaintGpu(dc, k);
        }
    }
}
