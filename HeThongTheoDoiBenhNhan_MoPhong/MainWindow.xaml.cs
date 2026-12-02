using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

namespace HealthcareWpfPublisher;

public partial class MainWindow : Window
{
    private const string BROKER = "broker.emqx.io";
    private const int PORT = 1883;

    private IMqttClient _mqttClient = null!;
    private readonly DispatcherTimer _timer;
    private readonly Random _random = new();
    private bool _isUpdatingSlider = false;

    // Danh sách các Node hiển thị lên DataGrid
    public ObservableCollection<SimulatedNode> Nodes { get; } = new();

    public MainWindow()
    {
        InitializeComponent();

        // Khởi tạo sẵn 3 thiết bị mẫu
        Nodes.Add(new SimulatedNode { DeviceId = "BAND_001", HeartRate = 78, SpO2 = 98, Battery = 92, Lat = 21.028511, Lng = 105.804817 });
        Nodes.Add(new SimulatedNode { DeviceId = "BAND_002", HeartRate = 85, SpO2 = 97, Battery = 76, Lat = 21.031200, Lng = 105.812400 });
        Nodes.Add(new SimulatedNode { DeviceId = "BAND_003", HeartRate = 72, SpO2 = 99, Battery = 64, Lat = 21.024100, Lng = 105.798500 });

        GridNodes.ItemsSource = Nodes;
        GridNodes.SelectedIndex = 0;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (s, e) => await BroadcastAllNodesAsync();

        Loaded += MainWindow_Loaded;
        Closing += async (s, e) =>
        {
            _timer.Stop();
            if (_mqttClient != null && _mqttClient.IsConnected)
                await _mqttClient.DisconnectAsync();
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var factory = new MqttFactory();
        _mqttClient = factory.CreateMqttClient();

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(BROKER, PORT)
            .WithClientId($"WPF_MultiNode_Sim_{Guid.NewGuid():N}")
            .WithCleanSession()
            .Build();

        try
        {
            await _mqttClient.ConnectAsync(options);
            StatusIndicator.Fill = Brushes.LimeGreen;
            TxtStatus.Text = $"Đã kết nối EMQX ({Nodes.Count} Nodes)";
            AppendLog("[OK] Bắt đầu mô phỏng luồng dữ liệu đa thiết bị...");
            _timer.Start();
        }
        catch (Exception ex)
        {
            StatusIndicator.Fill = Brushes.Red;
            TxtStatus.Text = "Lỗi kết nối Broker!";
            AppendLog($"[LỖI] {ex.Message}");
        }
    }

    // Thêm Node mới (BAND_004, BAND_005...)
    private void BtnAddNode_Click(object sender, RoutedEventArgs e)
    {
        int nextIndex = Nodes.Count + 1;
        string newId = $"BAND_{nextIndex:D3}";
        var newNode = new SimulatedNode
        {
            DeviceId = newId,
            HeartRate = _random.Next(70, 90),
            SpO2 = _random.Next(96, 100),
            Battery = _random.Next(50, 100),
            Lat = 21.028511 + (_random.NextDouble() - 0.5) * 0.02,
            Lng = 105.804817 + (_random.NextDouble() - 0.5) * 0.02
        };

        Nodes.Add(newNode);
        GridNodes.SelectedItem = newNode;
        TxtStatus.Text = $"Đã kết nối EMQX ({Nodes.Count} Nodes)";
        AppendLog($"[+] Đã thêm thiết bị mới: {newId}");
    }

    // Gửi dữ liệu của TẤT CẢ các Node đang được tích chọn (IsActive = true)
    private async Task BroadcastAllNodesAsync()
    {
        if (_mqttClient == null || !_mqttClient.IsConnected) return;

        foreach (var node in Nodes.Where(n => n.IsActive))
        {
            // Nếu bật chế độ dao động tự nhiên, chỉ số sẽ nhảy nhẹ +-2 đơn vị mỗi chu kỳ
            if (ChkAutoRandom.IsChecked == true)
            {
                node.HeartRate = Math.Clamp(node.HeartRate + _random.Next(-2, 3), 45, 175);
                node.SpO2 = Math.Clamp(node.SpO2 + _random.Next(-1, 2), 80, 100);

                // Cập nhật lại thanh trượt nếu Node này đang được chọn
                if (GridNodes.SelectedItem == node)
                {
                    SyncSlidersWithNode(node);
                }
            }

            var vitalData = new VitalPayload
            {
                DeviceId = node.DeviceId,
                HeartRate = node.HeartRate,
                SpO2 = node.SpO2,
                EcgSamples = Enumerable.Range(0, 10).Select(_ => _random.Next(490, 610)).ToArray(),
                Battery = node.Battery,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };

            string topic = $"healthcare/devices/{node.DeviceId}/vitals";
            string json = JsonSerializer.Serialize(vitalData);

            var msg = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(json)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .WithRetainFlag(false)
                .Build();

            await _mqttClient.PublishAsync(msg);

            /* Kiểm tra vượt ngưỡng nguy hiểm của từng Node
            if (node.HeartRate > 130 || node.SpO2 < 90)
            {
                await SendSosForNodeAsync(node, "AUTO_THRESHOLD");
            } */
        }

        int activeCount = Nodes.Count(n => n.IsActive);
        AppendLog($"[BROADCAST] Đã đẩy dữ liệu của {activeCount}/{Nodes.Count} thiết bị lên EMQX.");
    }

    // Bấm nút SOS trên từng dòng của DataGrid
    private async void BtnRowSos_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is SimulatedNode node)
        {
            await SendSosForNodeAsync(node, "MANUAL_SOS");
        }
    }

    private async Task SendSosForNodeAsync(SimulatedNode node, string alertType)
    {
        if (_mqttClient == null || !_mqttClient.IsConnected) return;

        var sosData = new SosPayload
        {
            DeviceId = node.DeviceId,
            AlertType = alertType,
            HeartRate = node.HeartRate,
            SpO2 = node.SpO2,
            Location = new GpsLocation { Lat = Math.Round(node.Lat, 6), Lng = Math.Round(node.Lng, 6) },
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };

        string topic = $"healthcare/devices/{node.DeviceId}/sos";
        string json = JsonSerializer.Serialize(sosData);

        var msg = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(json)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
            .WithRetainFlag(true)
            .Build();

        await _mqttClient.PublishAsync(msg);
        AppendLog($"🚨 [SOS - {node.DeviceId}] {alertType} | HR: {node.HeartRate} bpm | SpO2: {node.SpO2}%");
    }

    // Đồng bộ thanh trượt khi click chọn một dòng khác trong bảng
    private void GridNodes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridNodes.SelectedItem is SimulatedNode selectedNode)
        {
            TxtSelectedNode.Text = $"Đang điều khiển: {selectedNode.DeviceId}";
            SyncSlidersWithNode(selectedNode);
        }
    }

    private void SyncSlidersWithNode(SimulatedNode node)
    {
        _isUpdatingSlider = true;
        SliderHr.Value = node.HeartRate;
        SliderSpo2.Value = node.SpO2;
        TxtHrVal.Text = node.HeartRate.ToString();
        TxtSpo2Val.Text = $"{node.SpO2}%";
        _isUpdatingSlider = false;
    }

    // Cập nhật chỉ số vào Node đang chọn khi người dùng kéo thanh trượt
    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingSlider || GridNodes?.SelectedItem is not SimulatedNode selectedNode)
            return;

        // Tắt dao động ngẫu nhiên để giữ nguyên mức người dùng vừa kéo
        ChkAutoRandom.IsChecked = false;

        selectedNode.HeartRate = (int)SliderHr.Value;
        selectedNode.SpO2 = (int)SliderSpo2.Value;
        TxtHrVal.Text = selectedNode.HeartRate.ToString();
        TxtSpo2Val.Text = $"{selectedNode.SpO2}%";
    }

    private void AppendLog(string text)
    {
        TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\n");
        TxtLog.ScrollToEnd();
    }
}

// =========================================================================
// CÁC CLASS DỮ LIỆU & MODEL HIỂN THỊ UI (ĐẶT Ở CUỐI FILE)
// =========================================================================
public class SimulatedNode : INotifyPropertyChanged
{
    private bool _isActive = true;
    private int _heartRate;
    private int _spo2;

    public string DeviceId { get; set; } = string.Empty;
    public int Battery { get; set; }
    public double Lat { get; set; }
    public double Lng { get; set; }

    public bool IsActive
    {
        get => _isActive;
        set { _isActive = value; OnPropertyChanged(); }
    }

    public int HeartRate
    {
        get => _heartRate;
        set { _heartRate = value; OnPropertyChanged(); }
    }

    public int SpO2
    {
        get => _spo2;
        set { _spo2 = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class VitalPayload
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("heart_rate")]
    public int HeartRate { get; set; }

    [JsonPropertyName("spo2")]
    public int SpO2 { get; set; }

    [JsonPropertyName("ecg_samples")]
    public int[] EcgSamples { get; set; } = Array.Empty<int>();

    [JsonPropertyName("battery")]
    public int Battery { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}

public class SosPayload
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("alert_type")]
    public string AlertType { get; set; } = "MANUAL_SOS";

    [JsonPropertyName("heart_rate")]
    public int HeartRate { get; set; }

    [JsonPropertyName("spo2")]
    public int SpO2 { get; set; }

    [JsonPropertyName("location")]
    public GpsLocation Location { get; set; } = new();

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}

public class GpsLocation
{
    [JsonPropertyName("lat")]
    public double Lat { get; set; }

    [JsonPropertyName("lng")]
    public double Lng { get; set; }
}