using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace BubbleBar
{
    /// <summary>Colors, small element builders and animations shared by every bubble.</summary>
    class Theme
    {
        public readonly Brush Accent, Warm, Text, Muted, Dim, PillFill, PillEdge, Hover;
        public readonly Color PillColor, AccentColor;
        public readonly double Opacity;
        public readonly bool Light;
        readonly bool bare;         // the design draws the bubbles itself, behind the content

        static readonly FontFamily TextFont = new FontFamily("Segoe UI");
        static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        public Theme(Config c)
        {
            var d = new Config();
            bare = c.design != "classic";
            AccentColor = Parse(c.accent, d.accent);
            Accent = Solid(AccentColor);
            Warm = Solid(Parse(c.accentWarm, d.accentWarm));
            var pill = PillColor = Parse(c.pillColor, d.pillColor);
            // Dark text on light bubbles, light text on dark ones.
            bool light = Light = 0.299 * pill.R + 0.587 * pill.G + 0.114 * pill.B > 150;
            Text = Solid(light ? Color.FromRgb(0x14, 0x1C, 0x1A) : Color.FromRgb(0xF1, 0xF6, 0xF4));
            Muted = Solid(light ? Color.FromRgb(0x4B, 0x59, 0x55) : Color.FromRgb(0xA9, 0xB8, 0xB3));
            Dim = Solid(light ? Color.FromRgb(0xA3, 0xAE, 0xAB) : Color.FromRgb(0x5C, 0x6B, 0x67));
            Hover = Solid(light ? Color.FromArgb(0x1C, 0, 0, 0) : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));

            Opacity = Math.Max(0.2, Math.Min(1, c.pillOpacity));
            byte a = (byte)(255 * Opacity);
            PillFill = Gradient(Shift(pill, 12, a), Shift(pill, -5, a));
            PillEdge = light ? Gradient(Color.FromArgb(0xC0, 255, 255, 255), Color.FromArgb(0x30, 0, 0, 0))
                             : Gradient(Color.FromArgb(0x3C, 255, 255, 255), Color.FromArgb(0x12, 255, 255, 255));
        }

        public static Color Parse(string s, string fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(s); }
            catch (Exception) { return (Color)ColorConverter.ConvertFromString(fallback); }
        }
        static Color Shift(Color c, int by, byte a)
        {
            Func<byte, byte> f = v => (byte)Math.Max(0, Math.Min(255, v + by));
            return Color.FromArgb(a, f(c.R), f(c.G), f(c.B));
        }
        public static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Brush Gradient(Color top, Color bottom) { var b = new LinearGradientBrush(top, bottom, 90); b.Freeze(); return b; }

        public TextBlock Label(double size, Brush color, bool bold = false)
        {
            return new TextBlock
            {
                FontFamily = TextFont, FontSize = size, Foreground = color,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        public TextBlock Glyph(string g, double size, Brush color)
        {
            return new TextBlock { Text = g, FontFamily = IconFont, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>A rounded bubble with a soft shadow. The shadow is a separate layer so live content never redraws it.</summary>
        public Grid Pill(double height, Thickness padding, UIElement content)
        {
            Grid g;
            if (bare) { g = new Grid(); g.Children.Add(new Border { Background = Brushes.Transparent, Padding = padding, Child = content }); }
            else g = Card(content, padding, height / 2, 0);
            g.Height = height; g.Margin = new Thickness(4, 0, 4, 0); g.VerticalAlignment = VerticalAlignment.Center;
            return g;
        }

        /// <summary>The bubble surface itself: fill, thin edge and shadow, with room around it for the shadow.</summary>
        public Grid Card(UIElement content, Thickness padding, double radius, double room)
        {
            var r = new CornerRadius(radius);
            var g = new Grid { Margin = new Thickness(room) };
            g.Children.Add(new Border
            {
                CornerRadius = r, Margin = new Thickness(1), Background = Solid(PillColor), IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = 0.45 }
            });
            g.Children.Add(new Border { CornerRadius = r, Background = PillFill, BorderBrush = PillEdge, BorderThickness = new Thickness(1), Padding = padding, Child = content });
            return g;
        }

        public static void To(IAnimatable target, DependencyProperty p, double value, int ms = 160, bool bounce = false)
        {
            target.BeginAnimation(p, new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = bounce ? (IEasingFunction)new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut }
                                        : new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        /// <summary>Dark rounded menus and tooltips to match the bubbles.</summary>
        public ResourceDictionary MenuStyles()
        {
            const string xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='ToolTip'>
    <Setter Property='Placement' Value='Top'/><Setter Property='VerticalOffset' Value='-6'/><Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
      <Border Background='#F2121B19' BorderBrush='#33FFFFFF' BorderThickness='1' CornerRadius='10' Padding='11,5,11,6'>
        <ContentPresenter TextElement.Foreground='#F1F6F4' TextElement.FontFamily='Segoe UI' TextElement.FontSize='12'/>
      </Border></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ContextMenu'>
    <Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
      <Border Background='#FA121B19' BorderBrush='#33FFFFFF' BorderThickness='1' CornerRadius='12' Padding='5'><ItemsPresenter/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='#F1F6F4'/><Setter Property='FontFamily' Value='Segoe UI'/><Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
      <Border x:Name='B' Background='Transparent' CornerRadius='8' Padding='9,6,18,7' MinWidth='170'>
        <Grid><Grid.ColumnDefinitions><ColumnDefinition Width='20'/><ColumnDefinition/></Grid.ColumnDefinitions>
          <TextBlock x:Name='C' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='11' Foreground='#F1F6F4' VerticalAlignment='Center' Visibility='Hidden'/>
          <ContentPresenter Grid.Column='1' ContentSource='Header'/>
        </Grid></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='B' Property='Background' Value='#22FFFFFF'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='C' Property='Visibility' Value='Visible'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Margin='9,4' Background='#22FFFFFF'/></ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }
    }
}
