using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

class Prefs { public bool Glass { get; set; } public double Scale { get; set; } = 1; public string City { get; set; } = "Москва"; public string Theme { get; set; } = "Black"; public bool Snow { get; set; } }

partial class Island
{
    static readonly string PrefsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCIsland", "settings.json");
    static readonly HttpClient net = new() { Timeout = TimeSpan.FromSeconds(8) };
    Prefs prefs = new();
    readonly TextBlock weather = Text(13), watchText = Text(28), timerText = Text(28), miniTime = Text(15), artist = Text(12);
    readonly Marquee miniScroll = new(12), titleScroll = new(14);
    readonly System.Windows.Threading.DispatcherTimer outside = new() { Interval = TimeSpan.FromMilliseconds(30) };
    bool wasDown;
    readonly DockPanel mini = new();
    readonly StackPanel bars = new() { Orientation = Orientation.Horizontal, Height = 18 }, clocks = new(), options = new();
    readonly Stopwatch watch = new(), countdown = new();
    TimeSpan duration;
    DateTime weatherAt;
    bool barsOn, miniOn;
    double miniIslandWidth = 300;
    readonly Canvas snowCanvas = new() { IsHitTestVisible = false, ClipToBounds = true };
    readonly List<System.Windows.Shapes.Ellipse> flakes = new();
    readonly Random snowRandom = new();
    readonly System.Windows.Threading.DispatcherTimer snowTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };

    void InitExtras()
    {
        try { prefs = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(PrefsFile)) ?? new(); } catch { }
        for (int i = 0; i < 4; i++)
            bars.Children.Add(new System.Windows.Shapes.Rectangle { Width = 3, Height = 18, RadiusX = 1.5, RadiusY = 1.5, Margin = new(1.5, 0, 1.5, 0),
                Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), RenderTransformOrigin = new(.5, .5), RenderTransform = new ScaleTransform(1, .3) });
        DockPanel.SetDock(miniTime, Dock.Left); DockPanel.SetDock(bars, Dock.Right);
        miniScroll.Margin = new(12, 2, 10, 0);
        outside.Tick += (_, _) => CloseOnOutsideClick();
        outside.Start();
        mini.Children.Add(miniTime); mini.Children.Add(bars); mini.Children.Add(miniScroll);
        weather.TextAlignment = TextAlignment.Left; weather.Margin = new(0, 0, 0, 10);

        Row(clocks, "Секундомер", watchText,
            ("Старт / стоп", () => { if (watch.IsRunning) watch.Stop(); else watch.Start(); }), ("Сброс", watch.Reset));
        Row(clocks, "Таймер", timerText,
            ("+1 мин", () => duration += TimeSpan.FromMinutes(1)), ("+5 мин", () => duration += TimeSpan.FromMinutes(5)),
            ("Старт / пауза", () => { if (countdown.IsRunning) countdown.Stop(); else if (duration > TimeSpan.Zero) countdown.Start(); }),
            ("Сброс", () => { countdown.Reset(); duration = default; }));
        Row(options, "Стиль", null, ("Чёрный", () => Set(() => prefs.Glass = false)), ("Жидкое стекло", () => Set(() => prefs.Glass = true)));
        Row(options, "Оформление островка", null,
            ("Классика", () => Set(() => prefs.Theme = "Black")),
            ("🎄 Новый год", () => Set(() => prefs.Theme = "NewYear")),
            ("Лёд", () => Set(() => prefs.Theme = "Ice")),
            ("Неон", () => Set(() => prefs.Theme = "Neon")),
            ("Закат", () => Set(() => prefs.Theme = "Sunset")));
        Row(options, "Размер", null, ("Меньше", () => Set(() => prefs.Scale = .85)), ("Обычный", () => Set(() => prefs.Scale = 1)), ("Больше", () => Set(() => prefs.Scale = 1.15)));
        Row(options, "Погода", null, ("Сменить город", AskCity));
        Row(options, "Эффекты", null, ("❄ Снег: вкл / выкл", ToggleSnow));
        snowTimer.Tick += (_, _) => UpdateSnow();
        snowTimer.Start();
        ApplyPrefs();
    }

    // клик в любом месте вне окон островка сворачивает меню
    void CloseOnOutsideClick()
    {
        int left = Native.GetAsyncKeyState(1), right = Native.GetAsyncKeyState(2);
        bool down = ((left | right) & 0x8000) != 0;
        bool clicked = (down && !wasDown) || ((left | right) & 1) != 0;
        wasDown = down;
        if (!open || !clicked || !Native.GetCursorPos(out var point)) return;
        Native.GetWindowThreadProcessId(Native.WindowFromPoint(point), out int pid);
        if (pid == Environment.ProcessId) return;
        open = false; tab = 0; ShowTabs(); Render();
    }

    void Row(Panel page, string title, TextBlock value, params (string label, Action action)[] buttons)
    {
        var head = Text(12); head.Text = title; head.Foreground = Brushes.Gray; head.TextAlignment = TextAlignment.Left;
        page.Children.Add(head);
        if (value != null) page.Children.Add(value);
        var row = new WrapPanel { Margin = new(0, 4, 0, 8) };
        foreach (var (label, action) in buttons) row.Children.Add(Pill("", label, false, () => { action(); Render(); }));
        page.Children.Add(row);
    }

    void Set(Action change)
    {
        change(); ApplyPrefs();
        try { Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile)); File.WriteAllText(PrefsFile, JsonSerializer.Serialize(prefs)); }
        catch (Exception e) { status.Text = e.Message; }
    }

    void ToggleSnow() => Set(() => prefs.Snow = !prefs.Snow);

    void UpdateSnow()
    {
        if (!prefs.Snow || !IsVisible || snowCanvas.ActualWidth < 10 || snowCanvas.ActualHeight < 10)
        {
            if (flakes.Count > 0) { snowCanvas.Children.Clear(); flakes.Clear(); }
            return;
        }
        if (flakes.Count < 9 && snowRandom.NextDouble() < .18)
        {
            double size = 2.0 + snowRandom.NextDouble() * 2.2;
            var flake = new System.Windows.Shapes.Ellipse
            {
                Width = size, Height = size,
                Fill = new SolidColorBrush(Color.FromArgb((byte)(150 + snowRandom.Next(90)), 245, 250, 255)),
                IsHitTestVisible = false
            };
            flakes.Add(flake); snowCanvas.Children.Add(flake);
            Canvas.SetLeft(flake, snowRandom.NextDouble() * Math.Max(1, snowCanvas.ActualWidth - size));
            Canvas.SetTop(flake, -size - 2);
        }
        for (int i = flakes.Count - 1; i >= 0; i--)
        {
            var f = flakes[i];
            double y = Canvas.GetTop(f) + .65 + f.Width * .12;
            Canvas.SetTop(f, y);
            Canvas.SetLeft(f, Canvas.GetLeft(f) + Math.Sin(y * .035 + i) * .22);
            if (y > snowCanvas.ActualHeight + 4) { snowCanvas.Children.Remove(f); flakes.RemoveAt(i); }
        }
    }

    void ApplyPrefs()
    {
        static LinearGradientBrush Glass(string a, string b, string c) => new(new GradientStopCollection {
            new((Color)ColorConverter.ConvertFromString(a), 0), new((Color)ColorConverter.ConvertFromString(b), .5),
            new((Color)ColorConverter.ConvertFromString(c), 1) }, new Point(0, 0), new Point(1, 1));
        (Brush Background, Brush Accent) theme = prefs.Theme switch
        {
            "NewYear" => (Glass("#174B3B", "#102820", "#6B1F2B"), new SolidColorBrush(Color.FromRgb(238, 195, 91))),
            "Ice" => (Glass("#285C7A", "#122B43", "#397FA1"), new SolidColorBrush(Color.FromRgb(133, 220, 255))),
            "Neon" => (Glass("#3C1D65", "#11152E", "#155B63"), new SolidColorBrush(Color.FromRgb(100, 255, 220))),
            "Sunset" => (Glass("#713B55", "#241D3A", "#B76A45"), new SolidColorBrush(Color.FromRgb(255, 190, 133))),
            _ => (Brushes.Black, new SolidColorBrush(Color.FromRgb(220, 220, 220)))
        };
        capsule.Background = prefs.Glass ? Glass("#CC4A4E5A", "#B314161C", "#BF2A2E3A") : theme.Item1;
        capsule.BorderBrush = theme.Item2;
        capsule.BorderThickness = new(prefs.Glass || prefs.Theme != "Black" ? 1.2 : 0);
        foreach (System.Windows.Shapes.Rectangle bar in bars.Children) bar.Fill = theme.Item2;
        capsule.LayoutTransform = new ScaleTransform(prefs.Scale, prefs.Scale);
    }

    // отдельное обычное окно: островок не берёт фокус и не принимает клавиатуру
    void AskCity()
    {
        var box = new TextBox { Text = prefs.City, Margin = new(12), FontSize = 16 };
        var ok = new Button { Content = "Сохранить", IsDefault = true, Margin = new(12, 0, 12, 12) };
        var panel = new StackPanel(); panel.Children.Add(box); panel.Children.Add(ok);
        var dialog = new Window { Title = "Город", Content = panel, Width = 280, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
        ok.Click += (_, _) => { Set(() => prefs.City = box.Text.Trim()); weatherAt = default; dialog.Close(); };
        dialog.Show(); dialog.Activate(); box.Focus(); box.SelectAll();
    }

    async void UpdateWeather()
    {
        if (DateTime.Now < weatherAt) return;
        weatherAt = DateTime.Now.AddMinutes(15);
        try
        {
            using var geo = JsonDocument.Parse(await net.GetStringAsync(
                "https://geocoding-api.open-meteo.com/v1/search?count=1&language=ru&name=" + Uri.EscapeDataString(prefs.City)));
            var place = geo.RootElement.GetProperty("results")[0];
            string Num(string n) => place.GetProperty(n).GetDouble().ToString(CultureInfo.InvariantCulture);
            using var data = JsonDocument.Parse(await net.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?latitude={Num("latitude")}&longitude={Num("longitude")}&current=temperature_2m,weather_code"));
            var now = data.RootElement.GetProperty("current");
            int code = now.GetProperty("weather_code").GetInt32();
            string sky = code == 0 ? "☀ ясно" : code <= 3 ? "⛅ облачно" : code <= 48 ? "🌫 туман"
                : code is >= 71 and <= 77 or 85 or 86 ? "❄ снег" : code >= 95 ? "⛈ гроза" : "🌧 дождь";
            weather.Text = $"{now.GetProperty("temperature_2m").GetDouble():0}°  {place.GetProperty("name").GetString()} · {sky}";
        }
        catch { weather.Text = "Погода недоступна: " + prefs.City; weatherAt = DateTime.Now.AddMinutes(1); }
    }

    void RenderExtras(bool game, bool message)
    {
        UpdateWeather();
        watchText.Text = watch.Elapsed.ToString(@"hh\:mm\:ss");
        var left = duration - countdown.Elapsed;
        if (countdown.IsRunning && left <= TimeSpan.Zero)
        {
            countdown.Reset(); duration = left = default;
            System.Media.SystemSounds.Exclamation.Play();
            pending.Enqueue(("Таймер", "Время вышло"));
        }
        timerText.Text = TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds)).ToString(@"hh\:mm\:ss");
        if (!open && countdown.IsRunning) clock.Text += "  ⏱ " + left.ToString(@"mm\:ss");

        bool playing = (session != null || webActive) && playIcon.Text == "\uE769";
        miniOn = playing && !open && !message;
        mini.Visibility = miniOn ? Visibility.Visible : Visibility.Collapsed;
        if (miniOn)
        {
            clock.Visibility = Visibility.Collapsed;
            miniTime.Text = clock.Text;
            string shortTitle = song.Text.Split('\n')[0];
            var measured = new FormattedText(shortTitle, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double textWidth = measured.Width + 8;
            miniIslandWidth = textWidth >= 170 ? 300 : Math.Clamp(100 + textWidth, 150, 300);
            miniScroll.Set(shortTitle, miniIslandWidth - 100);
        }
        var lines = song.Text.Split('\n');
        titleScroll.Set(lines[0], cover.Visibility == Visibility.Visible ? 250 : 294);
        artist.Text = lines.Length > 1 ? lines[1] : "";
        if (miniOn != barsOn)
        {
            barsOn = miniOn;
            for (int i = 0; i < bars.Children.Count; i++)
                ((System.Windows.Shapes.Rectangle)bars.Children[i]).RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty,
                    miniOn ? new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(280 + i * 90)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
        }
        weather.Visibility = open && tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        clocks.Visibility = open && tab == 3 ? Visibility.Visible : Visibility.Collapsed;
        options.Visibility = open && tab == 4 ? Visibility.Visible : Visibility.Collapsed;
    }
}
