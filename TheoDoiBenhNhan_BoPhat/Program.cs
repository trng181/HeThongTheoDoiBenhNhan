using System.Text.Json;
using System.Text.Json.Serialization;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

const string BROKER = "broker.emqx.io";
const int PORT = 1883;
const string DEVICE_ID = "BAND_001";
const string TOPIC_VITALS = $"healthcare/devices/{DEVICE_ID}/vitals";
const string TOPIC_SOS = $"healthcare/devices/{DEVICE_ID}/sos";

var factory = new MqttFactory();
using var mqttClient = factory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer(BROKER, PORT)
    .WithClientId($"Wearable_Sim_{DEVICE_ID}_{Guid.NewGuid():N}")
    .WithCleanSession()
    .Build();

Console.WriteLine("Dang ket noi toi EMQX Broker...");
await mqttClient.ConnectAsync(options);
Console.WriteLine($"[OK] Thiet bi {DEVICE_ID} da ket noi thanh cong!");
Console.WriteLine("--> Nhan [S] de gia lap benh nhan bam nut SOS.");
Console.WriteLine("--> Nhan [A] de gia lap chi so vuot nguong nguy hiem.");
Console.WriteLine("--> Nhan [Q] de thoat.\n");

var random = new Random();
using var cts = new CancellationTokenSource();

// Luồng lắng nghe phím bấm giả lập SOS
_ = Task.Run(async () =>
{
    while (!cts.Token.IsCancellationRequested)
    {
        if (Console.KeyAvailable)
        {
            var key = Console.ReadKey(intercept: true).Key;
            if (key == ConsoleKey.S)
                await PublishSosAsync("MANUAL_SOS", 136, 90);
            else if (key == ConsoleKey.A)
                await PublishSosAsync("AUTO_THRESHOLD", 155, 86);
            else if (key == ConsoleKey.Q)
                cts.Cancel();
        }
        await Task.Delay(100);
    }
});

// Luồng gửi dữ liệu sinh tồn định kỳ mỗi 2 giây
while (!cts.Token.IsCancellationRequested)
{
    var vitalData = new VitalPayload
    {
        DeviceId = DEVICE_ID,
        HeartRate = random.Next(70, 95),
        SpO2 = random.Next(95, 100),
        EcgSamples = Enumerable.Range(0, 10).Select(_ => random.Next(490, 610)).ToArray(),
        Battery = 88,
        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
    };

    string jsonPayload = JsonSerializer.Serialize(vitalData);

    var message = new MqttApplicationMessageBuilder()
        .WithTopic(TOPIC_VITALS)
        .WithPayload(jsonPayload)
        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
        .WithRetainFlag(false)
        .Build();

    await mqttClient.PublishAsync(message, cts.Token);
    Console.WriteLine($"[VITALS] {vitalData.DeviceId} -> HR: {vitalData.HeartRate} bpm | SpO2: {vitalData.SpO2}% | ECG: {vitalData.EcgSamples.Length} mau");

    try
    {
        await Task.Delay(2000, cts.Token);
    }
    catch (TaskCanceledException)
    {
        break;
    }
}

await mqttClient.DisconnectAsync();
Console.WriteLine("Da ngat ket noi thiet bi.");

async Task PublishSosAsync(string alertType, int hr, int spo2)
{
    var sosData = new SosPayload
    {
        DeviceId = DEVICE_ID,
        AlertType = alertType,
        HeartRate = hr,
        SpO2 = spo2,
        Location = new GpsLocation { Lat = 21.028511, Lng = 105.804817 },
        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
    };

    string jsonSos = JsonSerializer.Serialize(sosData);

    var message = new MqttApplicationMessageBuilder()
        .WithTopic(TOPIC_SOS)
        .WithPayload(jsonSos)
        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
        .WithRetainFlag(true)
        .Build();

    await mqttClient.PublishAsync(message);

    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"\n[SOS SENT] >>> Da phat canh bao {sosData.AlertType} (HR: {sosData.HeartRate}, SpO2: {sosData.SpO2}%) <<<\n");
    Console.ResetColor();
}

// =========================================================================
// CÁC CLASS ĐÓNG GÓI DỮ LIỆU (ĐẶT Ở CUỐI FILE)
// =========================================================================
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