using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

const string BROKER = "broker.emqx.io";
const int PORT = 1883;
const string TOPIC_VITALS = "healthcare/devices/+/vitals";
const string TOPIC_SOS = "healthcare/devices/+/sos";

const string SQL_CONN_STR = @"Server=(localdb)\MSSQLLocalDB;Database=TheoDoiBenhNhan;Trusted_Connection=True;TrustServerCertificate=True;";

var factory = new MqttFactory();
using var mqttClient = factory.CreateMqttClient();

mqttClient.ApplicationMessageReceivedAsync += async e =>
{
    string topic = e.ApplicationMessage.Topic;
    string payload = Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment);

    if (string.IsNullOrWhiteSpace(payload))
        return;

    try
    {
        if (topic.EndsWith("/vitals"))
        {
            var vitalData = JsonSerializer.Deserialize<VitalPayload>(payload);
            if (vitalData != null)
            {
                await SaveVitalToSqlAsync(vitalData);
            }
        }
        else if (topic.EndsWith("/sos"))
        {
            var sosData = JsonSerializer.Deserialize<SosPayload>(payload);
            if (sosData != null)
            {
                await SaveSosToSqlAsync(sosData);
            }
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LOI] Topic: {topic} | Chi tiet: {ex.Message}");
    }
};

var options = new MqttClientOptionsBuilder()
    .WithTcpServer(BROKER, PORT)
    .WithClientId($"Healthcare_SqlWorker_{Guid.NewGuid():N}")
    .WithCleanSession()
    .Build();

Console.WriteLine("Dang ket noi EMQX Broker...");
await mqttClient.ConnectAsync(options);

var subscribeOptions = factory.CreateSubscribeOptionsBuilder()
    .WithTopicFilter(f => f.WithTopic(TOPIC_VITALS).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce))
    .WithTopicFilter(f => f.WithTopic(TOPIC_SOS).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce))
    .Build();

await mqttClient.SubscribeAsync(subscribeOptions);

Console.WriteLine("[OK] Bo nghe dang chay va ghi du lieu qua Stored Procedure!");
Console.WriteLine("Nhan Enter de dung chuong trinh...\n");

Console.ReadLine();
await mqttClient.DisconnectAsync();

// =========================================================================
// GỌI STORED PROCEDURE: sp_SaveVitalLog
// =========================================================================
async Task SaveVitalToSqlAsync(VitalPayload data)
{
    using var conn = new SqlConnection(SQL_CONN_STR);
    await conn.OpenAsync();

    using var cmd = new SqlCommand("sp_SaveVitalLog", conn);
    cmd.CommandType = CommandType.StoredProcedure;
    cmd.Parameters.AddWithValue("@DeviceCode", data.DeviceId);
    cmd.Parameters.AddWithValue("@Battery", data.Battery);
    cmd.Parameters.AddWithValue("@HeartRate", data.HeartRate);
    cmd.Parameters.AddWithValue("@SpO2", data.SpO2);
    cmd.Parameters.AddWithValue("@EcgSamples", JsonSerializer.Serialize(data.EcgSamples));

    await cmd.ExecuteNonQueryAsync();
    Console.WriteLine($"[SQL VITALS] {data.DeviceId} -> HR: {data.HeartRate} bpm | SpO2: {data.SpO2}% | Pin: {data.Battery}%");
}

// =========================================================================
// GỌI STORED PROCEDURE: sp_SaveSosAlert
// =========================================================================
async Task SaveSosToSqlAsync(SosPayload sos)
{
    using var conn = new SqlConnection(SQL_CONN_STR);
    await conn.OpenAsync();

    using var cmd = new SqlCommand("sp_SaveSosAlert", conn);
    cmd.CommandType = CommandType.StoredProcedure;
    cmd.Parameters.AddWithValue("@DeviceCode", sos.DeviceId);
    cmd.Parameters.AddWithValue("@AlertType", sos.AlertType);
    cmd.Parameters.AddWithValue("@HeartRate", sos.HeartRate);
    cmd.Parameters.AddWithValue("@SpO2", sos.SpO2);
    cmd.Parameters.AddWithValue("@Latitude", sos.Location.Lat);
    cmd.Parameters.AddWithValue("@Longitude", sos.Location.Lng);

    await cmd.ExecuteNonQueryAsync();

    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"🚨 [SQL SOS] Da luu canh bao khan cap tu {sos.DeviceId} ({sos.AlertType})!");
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