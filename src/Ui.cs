using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

// 공통 UI 부품: 어두운 카드 스타일 (메뉴·버튼·칩·스위치·창 틀)
namespace PinePulse
{
    static class Ui
    {
        public static readonly Color Bg = C("#15171D"), Panel = C("#1C1F27"), Card = C("#232733"), CardHi = C("#2B3040"), Line = C("#313747"),
            Text = C("#E9EDF5"), Sub = C("#8D96A8"), Dim = C("#5E6678"), Accent = C("#4FD1A1"), AccentDim = C("#1F4A3C"), Danger = C("#FF6B6B");
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic"), IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        public static SolidColorBrush B(Color c) { SolidColorBrush b = new SolidColorBrush(c); b.Freeze(); return b; }

        // 메뉴·스크롤바·입력칸 스타일 (XAML 을 실행 중에 읽어 앱 전체에 적용)
        public static void InstallStyles(Application app)
        {
            string x = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
<Style TargetType='ContextMenu'>
  <Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='HasDropShadow' Value='False'/><Setter Property='Foreground' Value='#E9EDF5'/>
  <Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI, Malgun Gothic'/><Setter Property='FontSize' Value='13'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
    <Border Background='#F51C1F27' BorderBrush='#3A4152' BorderThickness='1' CornerRadius='12' Padding='0,6' Margin='0,0,14,14' MinWidth='210'>
      <Border.Effect><DropShadowEffect BlurRadius='20' ShadowDepth='5' Opacity='0.5'/></Border.Effect>
      <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
    </Border></ControlTemplate></Setter.Value></Setter>
</Style>
<Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Background='#2EFFFFFF' Margin='12,5'/></ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType='MenuItem'>
  <Setter Property='Foreground' Value='#E9EDF5'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
    <Border x:Name='Bd' Background='Transparent' CornerRadius='7' Padding='8,7,12,7' Margin='6,1'>
      <Grid>
        <Grid.ColumnDefinitions><ColumnDefinition Width='26'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <ContentPresenter x:Name='Ico' ContentSource='Icon' VerticalAlignment='Center' HorizontalAlignment='Left'/>
        <TextBlock x:Name='Chk' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='12' Foreground='#4FD1A1' VerticalAlignment='Center' Visibility='Collapsed'/>
        <ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
        <TextBlock x:Name='Arr' Grid.Column='2' Text='&#xE76C;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Margin='18,0,0,0' VerticalAlignment='Center' Visibility='Collapsed' Foreground='#8D96A8'/>
        <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='2' VerticalOffset='-8' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'
               IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
          <Border Background='#F51C1F27' BorderBrush='#3A4152' BorderThickness='1' CornerRadius='12' Padding='0,6' Margin='0,0,14,14' MinWidth='180'>
            <Border.Effect><DropShadowEffect BlurRadius='20' ShadowDepth='5' Opacity='0.5'/></Border.Effect>
            <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
          </Border>
        </Popup>
      </Grid>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='#2A4FD1A1'/></Trigger>
      <Trigger Property='IsChecked' Value='True'><Setter TargetName='Chk' Property='Visibility' Value='Visible'/><Setter TargetName='Ico' Property='Visibility' Value='Hidden'/></Trigger>
      <Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='Arr' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='#5E6678'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType='ScrollBar'>
  <Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True'>
      <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='4' Background='#3DFFFFFF' Margin='2,2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    </Track></ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType='TextBox'>
  <Setter Property='Foreground' Value='#E9EDF5'/><Setter Property='CaretBrush' Value='#4FD1A1'/><Setter Property='FontSize' Value='13'/>
  <Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI, Malgun Gothic'/><Setter Property='SelectionBrush' Value='#4FD1A1'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
    <Border x:Name='Bd' Background='#232733' BorderBrush='#313747' BorderThickness='1' CornerRadius='8' Padding='10,7'>
      <ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Bd' Property='BorderBrush' Value='#4FD1A1'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType='ToolTip'>
  <Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='Foreground' Value='#E9EDF5'/><Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI, Malgun Gothic'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
    <Border Background='#F21C1F27' BorderBrush='#3A4152' BorderThickness='1' CornerRadius='7' Padding='9,5'><ContentPresenter/></Border>
  </ControlTemplate></Setter.Value></Setter>
</Style>
</ResourceDictionary>";
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(x));
        }

        public static TextBlock T(string s, double size = 13, Color? c = null, bool bold = false)
        {
            return new TextBlock { Text = s, FontSize = size, Foreground = B(c ?? Text), FontFamily = Font, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        }
        public static TextBlock G(int code, double size = 14, Color? c = null)
        {
            return new TextBlock { Text = char.ConvertFromUtf32(code), FontFamily = IconFont, FontSize = size, Foreground = B(c ?? Text), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
        public static MenuItem MI(string header, int glyph, Action click)
        {
            MenuItem m = new MenuItem { Header = header }; if (glyph > 0) m.Icon = G(glyph, 14, Sub); if (click != null) m.Click += delegate { click(); }; return m;
        }

        // 버튼: kind 0 보통, 1 강조, 2 위험, 3 글자만
        public static Border Btn(string text, int glyph, int kind, Action click)
        {
            Color bg = kind == 1 ? Accent : kind == 2 ? C("#3A2126") : kind == 3 ? Colors.Transparent : Card, fg = kind == 1 ? C("#0E2A20") : kind == 2 ? Danger : Text;
            Color hov = kind == 1 ? C("#6BE0B6") : kind == 2 ? C("#4A262D") : CardHi;
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (glyph > 0) { TextBlock g = G(glyph, 13, fg); g.Margin = new Thickness(0, 1, text.Length > 0 ? 7 : 0, 0); sp.Children.Add(g); }
            if (text.Length > 0) { TextBlock t = T(text, 13, fg, kind == 1); t.TextWrapping = TextWrapping.NoWrap; sp.Children.Add(t); }
            Border b = new Border { Background = B(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(text.Length > 0 ? 14 : 9, 7, text.Length > 0 ? 14 : 9, 7), Child = sp, Cursor = Cursors.Hand, BorderBrush = B(kind == 0 ? Line : Colors.Transparent), BorderThickness = new Thickness(1) };
            b.MouseEnter += delegate { b.Background = B(hov); }; b.MouseLeave += delegate { b.Background = B(bg); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; if (click != null) click(); };
            return b;
        }

        // 칩 묶음 (하나 고르기)
        public static WrapPanel Seg(string[] names, int cur, Action<int> pick)
        {
            WrapPanel wp = new WrapPanel(); List<Border> chips = new List<Border>();
            Action<int> paint = delegate(int sel) { for (int i = 0; i < chips.Count; i++) { bool on = i == sel; chips[i].Background = B(on ? AccentDim : Card); chips[i].BorderBrush = B(on ? Accent : Line); ((TextBlock)chips[i].Child).Foreground = B(on ? C("#BFF5DF") : Text); } };
            for (int i = 0; i < names.Length; i++)
            {
                int k = i; TextBlock t = T(names[i], 12.5); t.TextWrapping = TextWrapping.NoWrap;
                Border c = new Border { Child = t, CornerRadius = new CornerRadius(15), Padding = new Thickness(13, 6, 13, 7), Margin = new Thickness(0, 0, 6, 6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
                c.MouseLeftButtonUp += delegate { paint(k); pick(k); }; chips.Add(c); wp.Children.Add(c);
            }
            paint(cur); return wp;
        }

        // 켜고 끄는 스위치
        public static Border Switch(bool on, Action<bool> change)
        {
            bool[] st = { on };
            Border thumb = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 0, 0, 0), RenderTransform = new TranslateTransform(on ? 18 : 0, 0) };
            Border track = new Border { Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Child = thumb, Cursor = Cursors.Hand, Background = B(on ? Accent : C("#3A4152")) };
            track.MouseLeftButtonUp += delegate
            {
                st[0] = !st[0]; track.Background = B(st[0] ? Accent : C("#3A4152"));
                ((TranslateTransform)thumb.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(st[0] ? 18 : 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase() });
                change(st[0]);
            };
            return track;
        }

        // 설정 한 줄: 제목 + 설명 | 오른쪽 컨트롤
        public static Grid Row(string title, string desc, UIElement ctl)
        {
            Grid g = new Grid { Margin = new Thickness(0, 0, 0, 14) }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel l = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }; l.Children.Add(T(title, 13.5));
            if (!string.IsNullOrEmpty(desc)) { TextBlock d = T(desc, 12, Sub); d.Margin = new Thickness(0, 2, 0, 0); l.Children.Add(d); }
            g.Children.Add(l); FrameworkElement fe = (FrameworkElement)ctl; fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, 1); g.Children.Add(fe); return g;
        }
        public static StackPanel Block(string title, UIElement ctl)
        {
            StackPanel s = new StackPanel { Margin = new Thickness(0, 0, 0, 16) }; TextBlock t = T(title, 13.5); t.Margin = new Thickness(0, 0, 0, 8); s.Children.Add(t); s.Children.Add(ctl); return s;
        }
        public static TextBlock Head(string s) { TextBlock t = T(s, 11.5, Sub, true); t.Margin = new Thickness(0, 6, 0, 10); return t; }
        public static Border Box(UIElement child, double pad = 16) { return new Border { Background = B(Card), BorderBrush = B(Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(pad), Child = child, Margin = new Thickness(0, 0, 0, 12) }; }
        public static TextBox Input(string text) { return new TextBox { Text = text ?? "" }; }
        // 비어 있을 때 회색 안내 문구가 보이는 검색칸
        public static Grid Search(TextBox tb, string hint)
        {
            Grid g = new Grid(); g.Children.Add(tb);
            TextBlock h = T(hint, 13, Dim); h.Margin = new Thickness(12, 0, 0, 0); h.IsHitTestVisible = false; g.Children.Add(h);
            TextBlock ic = G(0xE721, 13, Dim); ic.HorizontalAlignment = HorizontalAlignment.Right; ic.Margin = new Thickness(0, 0, 12, 0); ic.IsHitTestVisible = false; g.Children.Add(ic);
            tb.TextChanged += delegate { h.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            return g;
        }

        // 둥근 어두운 창 틀 (제목 막대 + 닫기). body 에 내용을 넣는다
        public static Window Frame(string title, double w, double h, out Grid body)
        {
            Window win = new Window { Title = title, Width = w + 28, Height = h + 28, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = Font, Topmost = true, ShowInTaskbar = true };
            Grid root = new Grid(); root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) }); root.RowDefinitions.Add(new RowDefinition());
            Border frame = new Border { Margin = new Thickness(14), CornerRadius = new CornerRadius(14), Background = B(Bg), BorderBrush = B(Line), BorderThickness = new Thickness(1), Child = root, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.55 } };
            Grid bar = new Grid { Background = Brushes.Transparent }; bar.ColumnDefinitions.Add(new ColumnDefinition()); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel tl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            tl.Children.Add(new Image { Source = Brand.Logo(64), Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) }); tl.Children.Add(T(title, 13.5, Text, true));
            bar.Children.Add(tl);
            Border close = new Border { Width = 46, Height = 48, Background = Brushes.Transparent, Child = G(0xE711, 12, Sub), Cursor = Cursors.Hand, CornerRadius = new CornerRadius(0, 14, 0, 0) };
            close.MouseEnter += delegate { close.Background = B(C("#C4424A")); }; close.MouseLeave += delegate { close.Background = Brushes.Transparent; }; close.MouseLeftButtonUp += delegate { win.Close(); };
            Grid.SetColumn(close, 1); bar.Children.Add(close);
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ClickCount == 1) try { win.DragMove(); } catch { } };
            root.Children.Add(bar); body = new Grid(); Grid.SetRow(body, 1); root.Children.Add(body);
            win.Content = frame; win.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) win.Close(); };
            return win;
        }

        // 이름 묻기 같은 작은 입력 창
        public static string Ask(string title, string prompt, string value)
        {
            Grid body; Window w = Frame(title, 380, 170, out body); string[] result = { null };
            StackPanel sp = new StackPanel { Margin = new Thickness(20, 4, 20, 16) }; sp.Children.Add(T(prompt, 13, Sub)); TextBox tb = Input(value); tb.Margin = new Thickness(0, 10, 0, 14); sp.Children.Add(tb);
            StackPanel bt = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Action ok = delegate { result[0] = tb.Text; w.Close(); };
            Border c = Btn("취소", 0, 0, delegate { w.Close(); }); c.Margin = new Thickness(0, 0, 8, 0); bt.Children.Add(c); bt.Children.Add(Btn("확인", 0, 1, ok)); sp.Children.Add(bt);
            tb.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) ok(); };
            body.Children.Add(sp); w.Loaded += delegate { tb.Focus(); tb.SelectAll(); }; w.ShowDialog(); return result[0];
        }
    }
}
