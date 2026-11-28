using Perch.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Geometry = System.Windows.Media.Geometry;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace Perch.ViewModels;

internal sealed class DeviceCardViewModel : ObservableObject
{
    private static readonly Brush Mint = Freeze(new SolidColorBrush(Color.FromRgb(94, 234, 212)));
    private static readonly Brush Lavender = Freeze(new SolidColorBrush(Color.FromRgb(196, 181, 253)));
    private static readonly Brush Amber = Freeze(new SolidColorBrush(Color.FromRgb(252, 211, 77)));
    private static readonly Brush MintTile = Freeze(new SolidColorBrush(Color.FromArgb(0x1C, 94, 234, 212)));
    private static readonly Brush LavenderTile = Freeze(new SolidColorBrush(Color.FromArgb(0x1C, 196, 181, 253)));
    private static readonly Brush AmberTile = Freeze(new SolidColorBrush(Color.FromArgb(0x1C, 252, 211, 77)));
    private static readonly Brush Healthy = Freeze(new SolidColorBrush(Color.FromRgb(94, 234, 212)));
    private static readonly Brush Charging = Freeze(new SolidColorBrush(Color.FromRgb(96, 165, 250)));
    private static readonly Brush Warm = Freeze(new SolidColorBrush(Color.FromRgb(251, 191, 36)));
    private static readonly Brush Critical = Freeze(new SolidColorBrush(Color.FromRgb(251, 113, 133)));
    private static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromRgb(120, 131, 146)));
    private static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)));
    private static readonly Brush EmptyBar = Freeze(new SolidColorBrush(Color.FromRgb(54, 64, 76)));
    private static readonly Brush PercentNormal = Freeze(new SolidColorBrush(Color.FromRgb(244, 247, 250)));
    private static readonly Brush PercentLow = Freeze(new SolidColorBrush(Color.FromRgb(255, 184, 184)));
    private static readonly Brush StripTeal = Freeze(new SolidColorBrush(Color.FromRgb(15, 118, 110)));
    private static readonly Brush StripAmber = Freeze(new SolidColorBrush(Color.FromRgb(180, 83, 9)));
    private static readonly Brush StripCritical = Freeze(new SolidColorBrush(Color.FromRgb(180, 35, 24)));
    private static readonly Brush StripMuted = Freeze(new SolidColorBrush(Color.FromRgb(122, 134, 132)));

    private static readonly Geometry KeyboardGeometry = Geometry.Parse(
        "M3.2,7 H20.8 A2.2,2.2 0 0 1 23,9.2 V15.8 A2.2,2.2 0 0 1 20.8,18 H3.2 A2.2,2.2 0 0 1 1,15.8 V9.2 A2.2,2.2 0 0 1 3.2,7 Z " +
        "M5.4,10.9 H6.8 M8.8,10.9 H10.2 M12.2,10.9 H13.6 M15.6,10.9 H18 " +
        "M6.4,14.7 H17.6");

    private static readonly Geometry MouseGeometry = Geometry.Parse(
        "M12,2.4 C8.1,2.4 5.5,5.9 5.5,10.4 V14 C5.5,18.6 8.2,21.6 12,21.6 C15.8,21.6 18.5,18.6 18.5,14 V10.4 " +
        "C18.5,5.9 15.9,2.4 12,2.4 Z M12,2.7 V9.1 M9.8,6.9 H14.2");

    private static readonly Geometry ControllerGeometry = Geometry.Parse(
        "M7.4,6.2 H16.6 C19.6,6.2 21.4,8.3 21.9,11.3 L23.1,16.9 C23.5,19 21.8,20.9 19.7,20.9 " +
        "C18.3,20.9 17.2,20.1 16.3,19.1 L15.1,17.6 H8.9 L7.7,19.1 C6.8,20.1 5.7,20.9 4.3,20.9 " +
        "C2.2,20.9 0.5,19 0.9,16.9 L2.1,11.3 C2.6,8.3 4.4,6.2 7.4,6.2 Z " +
        "M8.2,11.9 H11.2 M9.7,10.4 V13.4 M15.1,11.1 H17.4 M15.5,13.5 H17.8");

    private int? _percent;
    private bool _isApproximate;
    private bool _isCharging;
    private bool _isFull;
    private bool _isWired;
    private bool _isConnected;
    private bool _isActive;
    private DateTimeOffset? _lastSeen;

    public DeviceCardViewModel(DeviceKind kind, string name, string detail)
    {
        Kind = kind;
        Name = name;
        Detail = detail;
        (AccentBrush, IconTileBrush, IconGeometry) = kind switch
        {
            DeviceKind.Keyboard => (Mint, MintTile, KeyboardGeometry),
            DeviceKind.Mouse => (Lavender, LavenderTile, MouseGeometry),
            _ => (Amber, AmberTile, ControllerGeometry)
        };

        UpdatePercentBrushes();
    }

    public DeviceKind Kind { get; }
    public string Name { get; }
    public string Detail { get; }
    public Brush AccentBrush { get; }
    public Brush IconTileBrush { get; }
    public Geometry IconGeometry { get; }

    public int? Percent => _percent;

    public bool IsConnected => _isConnected;

    public bool IsActive => _isActive;

    public bool HasBattery => _percent is not null;

    public string PercentText => _percent is null ? "—" : _isApproximate ? $"≈{_percent}" : _percent.Value.ToString();

    public double BarValue => _percent ?? 0;

    public bool IsCharging => _isCharging;

    public string StatusText
    {
        get
        {
            if (!_isConnected)
            {
                return "未连接";
            }

            if (_isCharging)
            {
                return "充电中";
            }

            if (_isFull)
            {
                return "已充满";
            }

            if (!_isActive)
            {
                return Kind switch
                {
                    DeviceKind.Mouse => "休眠",
                    DeviceKind.Controller => "待机",
                    _ => "待机"
                };
            }

            if (_isWired)
            {
                return "有线";
            }

            if (_percent is <= 15)
            {
                return "低电量";
            }

            return _percent is null ? "已连接" : "在线";
        }
    }

    public Brush StatusBrush
    {
        get
        {
            if (!_isConnected)
            {
                return Muted;
            }

            if (_isCharging)
            {
                return Charging;
            }

            if (_isFull)
            {
                return Healthy;
            }

            if (!_isActive)
            {
                return Warm;
            }

            if (_percent is <= 15)
            {
                return Critical;
            }

            return Healthy;
        }
    }

    public Brush BatteryBrush { get; private set; } = EmptyBar;
    public Brush TrackBrush => Track;
    public Brush PercentForeground { get; private set; } = PercentNormal;
    public Brush StripValueBrush { get; private set; } = StripMuted;
    public double RowOpacity => !_isConnected ? 0.58 : _isActive ? 1.0 : 0.82;

    public string FreshnessText
    {
        get
        {
            if (_lastSeen is null)
            {
                return "尚无电量数据";
            }

            var age = DateTimeOffset.Now - _lastSeen.Value;
            if (age < TimeSpan.FromSeconds(8))
            {
                return "刚刚更新";
            }

            if (age < TimeSpan.FromMinutes(1))
            {
                return $"{Math.Max(1, (int)age.TotalSeconds)} 秒前更新";
            }

            return $"{Math.Max(1, (int)age.TotalMinutes)} 分钟前更新";
        }
    }

    public void Apply(DeviceReading reading)
    {
        _percent = reading.Percent;
        _isApproximate = reading.IsApproximate;
        _isCharging = reading.IsCharging;
        _isFull = reading.IsFull;
        _isWired = reading.IsWired;
        _isConnected = reading.IsConnected;
        _isActive = reading.IsActive;
        _lastSeen = reading.LastSeen;
        UpdatePercentBrushes();

        Raise(nameof(Percent));
        Raise(nameof(PercentText));
        Raise(nameof(BarValue));
        Raise(nameof(IsCharging));
        Raise(nameof(IsConnected));
        Raise(nameof(IsActive));
        Raise(nameof(HasBattery));
        Raise(nameof(StatusText));
        Raise(nameof(StatusBrush));
        Raise(nameof(BatteryBrush));
        Raise(nameof(PercentForeground));
        Raise(nameof(StripValueBrush));
        Raise(nameof(RowOpacity));
        Raise(nameof(FreshnessText));
    }

    private void UpdatePercentBrushes()
    {
        if (_percent is null || !_isConnected)
        {
            BatteryBrush = EmptyBar;
            PercentForeground = _isConnected ? PercentNormal : Muted;
            StripValueBrush = StripMuted;
            return;
        }

        if (_isCharging)
        {
            BatteryBrush = Charging;
            PercentForeground = _percent <= 15 ? PercentLow : PercentNormal;
            StripValueBrush = StripTeal;
            return;
        }

        BatteryBrush = _percent switch
        {
            >= 60 => Healthy,
            >= 25 => Warm,
            _ => Critical
        };
        PercentForeground = _percent <= 15 ? PercentLow : PercentNormal;
        StripValueBrush = _percent switch
        {
            <= 15 => StripCritical,
            <= 30 => StripAmber,
            _ => StripTeal
        };
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
