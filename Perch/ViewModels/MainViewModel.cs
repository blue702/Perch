using System.Collections.ObjectModel;
using System.ComponentModel;
using Perch.Models;

namespace Perch.ViewModels;

internal sealed class MainViewModel : ObservableObject
{
    private string _summaryText = "正在读取设备…";
    private string _syncText = "准备中";
    private string _tooltipText = "正在读取外设电量…";
    private bool _autoStart;
    private bool _isRefreshing;

    public MainViewModel()
    {
        Devices = new ObservableCollection<DeviceCardViewModel>
        {
            new(DeviceKind.Keyboard, "VGN V98 Pro", "2.4G · 机械键盘"),
            new(DeviceKind.Mouse, "Delux 鼠标", "2.4G · 无线鼠标"),
            new(DeviceKind.Controller, "Xbox 手柄", "蓝牙 · 无线控制器")
        };

        foreach (var device in Devices)
        {
            device.PropertyChanged += OnDevicePropertyChanged;
        }

        RebuildStripItems();
    }

    public ObservableCollection<DeviceCardViewModel> Devices { get; }

    public ObservableCollection<StripDeviceItem> StripItems { get; } = new();

    public string SummaryText
    {
        get => _summaryText;
        private set => Set(ref _summaryText, value);
    }

    public string SyncText
    {
        get => _syncText;
        private set => Set(ref _syncText, value);
    }

    public string TooltipText
    {
        get => _tooltipText;
        private set => Set(ref _tooltipText, value);
    }

    public bool AutoStart
    {
        get => _autoStart;
        set => Set(ref _autoStart, value);
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        set => Set(ref _isRefreshing, value);
    }

    public void Apply(DeviceSnapshot snapshot)
    {
        foreach (var reading in snapshot.Devices)
        {
            var card = Devices.FirstOrDefault(d => d.Kind == reading.Kind);
            card?.Apply(reading);
        }

        var connected = Devices.Count(d => d.IsConnected);
        var active = Devices.Count(d => d.IsActive);

        SummaryText = connected switch
        {
            0 => "等待设备",
            _ when active == Devices.Count && Devices.All(d => d.IsConnected) => "全部在线",
            _ => $"{active} 台活跃 · {connected} 台已连接"
        };

        var age = DateTimeOffset.Now - snapshot.GeneratedAt;
        SyncText = age < TimeSpan.FromSeconds(6) ? "刚刚同步" : $"{(int)Math.Max(1, age.TotalSeconds)} 秒前同步";
        TooltipText = string.Join(Environment.NewLine, Devices.Select(d =>
            $"{d.Name}  {(d.HasBattery ? d.PercentText + "%" : "—")}  ·  {d.StatusText}"))
            + Environment.NewLine + Environment.NewLine
            + "单击打开面板 · 右键菜单调整位置和样式 · 浮动时可拖动";
        IsRefreshing = false;
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeviceCardViewModel.IsConnected))
        {
            RebuildStripItems();
        }
    }

    private void RebuildStripItems()
    {
        var visible = Devices.Where(d => d.IsConnected).ToList();
        if (StripItems.Count == visible.Count &&
            StripItems.Select(item => item.Device).SequenceEqual(visible))
        {
            return;
        }

        StripItems.Clear();
        for (var index = 0; index < visible.Count; index++)
        {
            StripItems.Add(new StripDeviceItem(visible[index], index > 0));
        }
    }
}

internal sealed class StripDeviceItem
{
    public StripDeviceItem(DeviceCardViewModel device, bool showLeadingSeparator)
    {
        Device = device;
        ShowLeadingSeparator = showLeadingSeparator;
    }

    public DeviceCardViewModel Device { get; }
    public bool ShowLeadingSeparator { get; }
}
