// Adapted from SportScout v2 tests/SportScout.Design.Tests/ThaiTextTests.cs (read-only reference, C:\dev\SportScout); namespace changed, buttons added.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Theming;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Thai tone marks and lower vowels must not be cut by the styled controls: the ink left in a styled TextBox / Button is at least 98% of the ink of a plain TextBlock
/// with the same font, size and text (criterion from v2 T34).
/// </summary>
public sealed class ThaiTextTests
{
    private const string Text = "ปู๊ ผู้ ที่ ซึ้ง กั๊ก นั้น ทั้ง เสี่ยง ชื่อ ฎุ ฐู ญุ ฤๅ";

    public static TheoryData<ThemeKind, string, double> Cases
    {
        get
        {
            var data = new TheoryData<ThemeKind, string, double>();
            foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
            {
                foreach (var control in new[] { "TextBox", "Button" })
                {
                    foreach (var dpi in new[] { 96.0, 120.0, 192.0 })
                    {
                        data.Add(theme, control, dpi);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Styled_control_keeps_at_least_98_percent_of_the_ink_of_a_text_block(ThemeKind theme, string control, double dpi)
    {
        var (styled, plain) = Sta.Run(() =>
        {
            Border Surface(FrameworkElement child, string background)
            {
                var surface = new Border { Width = 640, Height = 80, Child = child };
                ThemeManager.Apply(surface.Resources, theme);
                surface.SetResourceReference(Border.BackgroundProperty, background);
                child.VerticalAlignment = VerticalAlignment.Center;
                child.HorizontalAlignment = HorizontalAlignment.Left;
                return surface;
            }

            FrameworkElement element;
            string background;
            if (control == "TextBox")
            {
                var box = new TextBox { Text = Text, BorderThickness = new Thickness(0) };
                box.SetResourceReference(Control.BackgroundProperty, "Surface.Panel");
                element = box;
                background = "Surface.Panel";
            }
            else
            {
                var button = new Button { Content = Text, BorderThickness = new Thickness(0) };
                element = button;
                background = "Surface.Raised";
            }

            var block = new TextBlock { Text = Text, Margin = new Thickness(9, 0, 9, 0) };
            var styledSurface = Surface(element, background);
            var plainSurface = Surface(block, background);
            block.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Family.Ui");
            block.SetResourceReference(TextBlock.FontSizeProperty, "Control.FontSize");
            block.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            if (control == "Button")
            {
                block.SetResourceReference(TextBlock.FontWeightProperty, "Font.Weight.Medium");
            }

            foreach (var surface in new[] { styledSurface, plainSurface })
            {
                surface.Measure(new Size(640, 80));
                surface.Arrange(new Rect(0, 0, 640, 80));
                surface.UpdateLayout();
            }

            return (Ink(styledSurface, dpi), Ink(plainSurface, dpi));
        });
        Assert.True(plain > 0, $"no ink measured for the TextBlock (styled ink {styled})");
        var ratio = (double)styled / plain;
        Assert.True(ratio >= 0.98, $"{theme}/{control}/{dpi} DPI: styled ink {styled} vs TextBlock ink {plain} = {ratio:P1}");
    }

    private static long Ink(FrameworkElement element, double dpi)
    {
        var scale = dpi / 96.0;
        var width = (int)Math.Ceiling(element.ActualWidth * scale);
        var height = (int)Math.Ceiling(element.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        long ink = 0;
        var b0 = pixels[0];
        var g0 = pixels[1];
        var r0 = pixels[2];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            ink += Math.Abs(pixels[i] - b0) + Math.Abs(pixels[i + 1] - g0) + Math.Abs(pixels[i + 2] - r0);
        }

        return ink;
    }
}
