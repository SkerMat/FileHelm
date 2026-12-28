using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FileHelm
{
    internal enum BlurMode { None, Soft, Frosted }

    // Let the desktop compositor blur only what is behind the window.
    // WPF keeps drawing the file list and its controls at full opacity.
    internal sealed class GlassBackdrop
    {
        const int SystemBackdropType = 38, Auto = 0, DesktopAcrylic = 3;
        const int AccentPolicyAttribute = 19, TransparentGradient = 2, BlurBehind = 3, AcrylicBlurBehind = 4;
        readonly HwndSource source;
        readonly Color originalBackground;
        bool acrylic, accent;

        [StructLayout(LayoutKind.Sequential)]
        struct Margins { public int Left, Right, Top, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct AccentPolicy { public int State, Flags, Tint, Animation; }
        [StructLayout(LayoutKind.Sequential)]
        struct AttributeData { public int Attribute; public IntPtr Data; public UIntPtr Size; }

        [DllImport("dwmapi.dll")]
        static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        static extern bool SetWindowCompositionAttribute(IntPtr window, ref AttributeData data);

        internal GlassBackdrop(Window window)
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            originalBackground = source.CompositionTarget.BackgroundColor;
        }

        unsafe bool SetAccent(int state)
        {
            // Explicit tint prevents Windows from filling the maximized window with its accent color.
            const int UseGradientColor = 2;
            var policy = new AccentPolicy { State = state, Flags = state == TransparentGradient ? UseGradientColor : 0,
                Tint = state == TransparentGradient ? 0x01000000 : 0x10000000 };
            var data = new AttributeData {
                Attribute = AccentPolicyAttribute, Data = (IntPtr)(&policy), Size = (UIntPtr)sizeof(AccentPolicy)
            };
            try { return SetWindowCompositionAttribute(source.Handle, ref data); }
            catch (EntryPointNotFoundException) { return false; }
        }

        void Reset()
        {
            if (accent) SetAccent(0);
            if (acrylic)
            {
                int normal = Auto;
                var margins = new Margins();
                DwmSetWindowAttribute(source.Handle, SystemBackdropType, ref normal, sizeof(int));
                DwmExtendFrameIntoClientArea(source.Handle, ref margins);
            }
            if (accent || acrylic) source.CompositionTarget.BackgroundColor = originalBackground;
            acrylic = accent = false;
        }

        internal bool Apply(bool enabled, BlurMode mode)
        {
            Reset();
            if (!enabled || SystemParameters.HighContrast) return false;
            if (mode == BlurMode.None) accent = SetAccent(TransparentGradient);
            if (mode == BlurMode.Soft) accent = SetAccent(BlurBehind);
            int backdrop = DesktopAcrylic;
            acrylic = !accent && DwmSetWindowAttribute(source.Handle, SystemBackdropType, ref backdrop, sizeof(int)) == 0;
            if (acrylic)
            {
                var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                if (DwmExtendFrameIntoClientArea(source.Handle, ref margins) != 0) Reset();
            }
            // Windows 10 and early Windows 11 have no system backdrop attribute.
            if (!acrylic && !accent) accent = SetAccent(AcrylicBlurBehind);
            if (acrylic || accent) source.CompositionTarget.BackgroundColor = Colors.Transparent;
            return acrylic || accent;
        }
    }
}
