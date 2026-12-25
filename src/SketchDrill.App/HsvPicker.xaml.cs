using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public partial class HsvPicker : UserControl
{
    private double _saturation, _brightness = 0.5;

    public HsvPicker()
    {
        InitializeComponent();
        Update();
    }

    public Rgb Value => ColorMath.FromHsv(new Hsv(HueSlider.Value, _saturation, _brightness));

    public void Reset()
    {
        HueSlider.Value = 0;
        _saturation = 0;
        _brightness = 0.5;
        Update();
    }

    private void Update()
    {
        // Slider bisa memicu kejadian sebelum semua kontrol siap.
        if (HueFill == null || Dot == null || Preview == null) return;
        HueFill.Fill = ImageTools.Brush(ColorMath.FromHsv(new Hsv(HueSlider.Value, 1, 1)));
        Preview.Background = ImageTools.Brush(Value);
        Canvas.SetLeft(Dot, _saturation * Square.Width - Dot.Width / 2);
        Canvas.SetTop(Dot, (1 - _brightness) * Square.Height - Dot.Height / 2);
    }

    private void Pick(MouseEventArgs e)
    {
        var p = e.GetPosition(Square);
        _saturation = Math.Clamp(p.X / Square.Width, 0, 1);
        _brightness = 1 - Math.Clamp(p.Y / Square.Height, 0, 1);
        Update();
    }

    private void OnSquareDown(object sender, MouseButtonEventArgs e)
    {
        Square.CaptureMouse();
        Pick(e);
    }

    private void OnSquareMove(object sender, MouseEventArgs e)
    {
        if (Square.IsMouseCaptured) Pick(e);
    }

    private void OnSquareUp(object sender, MouseButtonEventArgs e) => Square.ReleaseMouseCapture();

    private void OnHueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Update();
}
