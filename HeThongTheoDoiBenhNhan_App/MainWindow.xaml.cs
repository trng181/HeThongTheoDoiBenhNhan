using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.SqlClient;

namespace HealthcareUserApp;

public partial class MainWindow : Window
{
    private const string SQL_CONN_STR = @"Server=(localdb)\MSSQLLocalDB;Database=TheoDoiBenhNhan;Trusted_Connection=True;TrustServerCertificate=True;";

    private UserAccount? _currentUser;
    private readonly DispatcherTimer _refreshTimer;
    private int _selectedDocPatientId = 0;

    public MainWindow()
    {
        InitializeComponent();

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += async (s, e) => await RefreshCurrentRoleDataAsync();
    }

    // =========================================================================
    // 1. ĐĂNG NHẬP QUA STORED PROCEDURE: sp_LoginUser
    // =========================================================================
    private async void BtnLogin_Click(object sender, RoutedEventArgs e)
    {
        string username = TxtUsername.Text.Trim();
        string password = TxtPassword.Password.Trim();

        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            MessageBox.Show("Vui lòng nhập đầy đủ tên đăng nhập và mật khẩu!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        using var cmd = new SqlCommand("sp_LoginUser", conn);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@Username", username);
        cmd.Parameters.AddWithValue("@PasswordHash", password);

        using var reader = await cmd.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            _currentUser = new UserAccount
            {
                Id = reader.GetInt32(0),
                Username = reader.GetString(1),
                FullName = reader.GetString(2),
                Role = reader.GetString(3)
            };

            ViewLogin.Visibility = Visibility.Collapsed;
            ViewMain.Visibility = Visibility.Visible;
            TxtRoleBadge.Text = $"VAI TRÒ: {_currentUser.Role}";
            TxtWelcomeUser.Text = $"Xin chào, {_currentUser.FullName}";

            PanelAdmin.Visibility = _currentUser.Role == "ADMIN" ? Visibility.Visible : Visibility.Collapsed;
            PanelDoctor.Visibility = _currentUser.Role == "DOCTOR" ? Visibility.Visible : Visibility.Collapsed;
            PanelPatient.Visibility = _currentUser.Role == "PATIENT" ? Visibility.Visible : Visibility.Collapsed;

            await LoadInitialDataForRoleAsync();
            _refreshTimer.Start();
        }
        else
        {
            MessageBox.Show("Sai tên đăng nhập hoặc mật khẩu!", "Lỗi đăng nhập", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnLogout_Click(object sender, RoutedEventArgs e)
    {
        _refreshTimer.Stop();
        _currentUser = null;
        _selectedDocPatientId = 0;

        TxtUsername.Clear();
        TxtPassword.Clear();

        ViewMain.Visibility = Visibility.Collapsed;
        ViewLogin.Visibility = Visibility.Visible;
    }

    private async Task LoadInitialDataForRoleAsync()
    {
        if (_currentUser == null) return;

        if (_currentUser.Role == "ADMIN")
        {
            await LoadAdminDataAsync();
        }
        else if (_currentUser.Role == "DOCTOR")
        {
            await LoadDoctorDataAsync();
        }
        else if (_currentUser.Role == "PATIENT")
        {
            await LoadPatientProfileAsync();
            await LoadPatientDataAsync();
        }
    }

    private async Task RefreshCurrentRoleDataAsync()
    {
        if (_currentUser == null) return;

        if (_currentUser.Role == "DOCTOR")
            await LoadDoctorDataAsync();
        else if (_currentUser.Role == "PATIENT")
            await LoadPatientDataAsync();
    }

    // =========================================================================
    // 2. XỬ LÝ NGHIỆP VỤ ADMIN (DÙNG VIEW & PROC)
    // =========================================================================
    private async Task LoadAdminDataAsync()
    {
        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        var users = new List<UserAccount>();
        using (var cmd = new SqlCommand("SELECT Id, Username, FullName, Role, ISNULL(PhoneNumber, '') FROM [User]", conn))
        using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                users.Add(new UserAccount
                {
                    Id = r.GetInt32(0),
                    Username = r.GetString(1),
                    FullName = r.GetString(2),
                    Role = r.GetString(3),
                    PhoneNumber = r.GetString(4)
                });
            }
        }
        GridAdminUsers.ItemsSource = users;
        CboAdminPatients.ItemsSource = users.Where(u => u.Role == "PATIENT").ToList();
        CboAssignPatient.ItemsSource = users.Where(u => u.Role == "PATIENT").ToList();
        CboAssignDoctor.ItemsSource = users.Where(u => u.Role == "DOCTOR").ToList();

        var devices = new List<AdminDeviceItem>();
        string sqlDev = "SELECT DeviceId, DeviceCode, PatientName, BatteryLevel, LastSeen, ConnectionStatus FROM vw_AdminDeviceStatus";
        using (var cmd = new SqlCommand(sqlDev, conn))
        using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                devices.Add(new AdminDeviceItem
                {
                    Id = r.GetInt32(0),
                    DeviceCode = r.GetString(1),
                    PatientName = r.GetString(2),
                    BatteryLevel = r.GetInt32(3),
                    LastSeen = r.IsDBNull(4) ? "---" : r.GetDateTime(4).ToString("HH:mm:ss dd/MM"),
                    ConnectionStatus = r.GetString(5)
                });
            }
        }
        GridAdminDevices.ItemsSource = devices;

        var assigns = new List<AdminAssignmentItem>();
        string sqlAssign = "SELECT AssignmentId, DoctorName, PatientName, AssignedAt FROM vw_AdminDoctorAssignment";
        using (var cmd = new SqlCommand(sqlAssign, conn))
        using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                assigns.Add(new AdminAssignmentItem
                {
                    Id = r.GetInt32(0),
                    DoctorName = r.GetString(1),
                    PatientName = r.GetString(2),
                    AssignedAt = r.GetDateTime(3).ToString("dd/MM/yyyy HH:mm")
                });
            }
        }
        GridAdminAssignments.ItemsSource = assigns;
    }

    private async void BtnAdminAssignDevice_Click(object sender, RoutedEventArgs e)
    {
        string code = TxtAdminDeviceCode.Text.Trim();
        if (string.IsNullOrEmpty(code) || CboAdminPatients.SelectedValue == null) return;
        int patientId = (int)CboAdminPatients.SelectedValue;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        using var cmd = new SqlCommand("sp_AssignDeviceToPatient", conn);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@DeviceCode", code);
        cmd.Parameters.AddWithValue("@PatientId", patientId);
        await cmd.ExecuteNonQueryAsync();

        await LoadAdminDataAsync();
        MessageBox.Show($"Đã gán thiết bị {code} thành công!");
    }

    private async void BtnAdminAssignDoctor_Click(object sender, RoutedEventArgs e)
    {
        if (CboAssignDoctor.SelectedValue == null || CboAssignPatient.SelectedValue == null) return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();
        try
        {
            string sql = "INSERT INTO DoctorAssignment (DoctorId, PatientId) VALUES (@docId, @patId)";
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@docId", (int)CboAssignDoctor.SelectedValue);
            cmd.Parameters.AddWithValue("@patId", (int)CboAssignPatient.SelectedValue);
            await cmd.ExecuteNonQueryAsync();
            await LoadAdminDataAsync();
        }
        catch
        {
            MessageBox.Show("Bác sĩ này đã được phân công cho bệnh nhân này rồi!");
        }
    }

    private async void BtnAdminAddUser_Click(object sender, RoutedEventArgs e)
    {
        string user = TxtNewUser.Text.Trim();
        string name = TxtNewFullName.Text.Trim();
        string role = (CboNewRole.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "PATIENT";
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(name)) return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();
        string sql = @"
            INSERT INTO [User] (Username, PasswordHash, FullName, Role) VALUES (@u, '123456', @n, @r);
            IF @r = 'PATIENT' INSERT INTO PatientProfile (PatientId) VALUES (SCOPE_IDENTITY());";
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@u", user);
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@r", role);
        await cmd.ExecuteNonQueryAsync();

        TxtNewUser.Clear();
        TxtNewFullName.Clear();
        await LoadAdminDataAsync();
    }

    // =========================================================================
    // 3. XỬ LÝ NGHIỆP VỤ BÁC SĨ (DÙNG VIEW & PROC)
    // =========================================================================
    private async Task LoadDoctorDataAsync()
    {
        if (_currentUser == null) return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        // 1. Lấy danh sách bệnh nhân từ View: vw_PatientLatestVitals
        var patients = new List<DoctorPatientItem>();
        string sqlPat = @"
            SELECT v.PatientId, v.PatientName, v.DeviceCode, v.BatteryLevel,
                   v.HeartRate, v.SpO2, v.EcgSamples,
                   v.ChronicDisease, v.EmergencyContactName, v.EmergencyContactPhone,
                   v.HrMaxThreshold, v.SpO2MinThreshold
            FROM vw_PatientLatestVitals v
            JOIN DoctorAssignment da ON v.PatientId = da.PatientId
            WHERE da.DoctorId = @docId";

        using (var cmd = new SqlCommand(sqlPat, conn))
        {
            cmd.Parameters.AddWithValue("@docId", _currentUser.Id);
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                patients.Add(new DoctorPatientItem
                {
                    PatientId = r.GetInt32(0),
                    PatientName = r.GetString(1),
                    DeviceCode = r.GetString(2),
                    BatteryLevel = r.GetInt32(3),
                    HeartRate = r.GetInt32(4),
                    SpO2 = r.GetInt32(5),
                    EcgJson = r.GetString(6),
                    ChronicDisease = r.GetString(7),
                    EmergencyContactName = r.GetString(8),
                    EmergencyPhone = r.GetString(9),
                    HrMax = r.GetInt32(10),
                    SpO2Min = r.GetInt32(11)
                });
            }
        }

        GridDocPatients.ItemsSource = patients;

        var activePat = patients.FirstOrDefault(p => p.PatientId == _selectedDocPatientId) ?? patients.FirstOrDefault();
        if (activePat != null)
        {
            _selectedDocPatientId = activePat.PatientId;
            UpdateDoctorDetailPanel(activePat);
        }

        // 2. Lấy danh sách SOS chưa xử lý kèm tọa độ từ View: vw_PendingSosAlerts
        var sosList = new List<DoctorSosItem>();
        string sqlSos = @"
            SELECT AlertId, PatientName, AlertType, HeartRate, SpO2, Latitude, Longitude
            FROM vw_PendingSosAlerts
            WHERE DoctorId = @docId
            ORDER BY AlertId DESC";

        using (var cmd = new SqlCommand(sqlSos, conn))
        {
            cmd.Parameters.AddWithValue("@docId", _currentUser.Id);
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                double? lat = r.IsDBNull(5) ? null : r.GetDouble(5);
                double? lng = r.IsDBNull(6) ? null : r.GetDouble(6);

                sosList.Add(new DoctorSosItem
                {
                    AlertId = r.GetInt32(0),
                    PatientName = r.GetString(1),
                    AlertType = r.GetString(2),
                    VitalSummary = $"{r.GetInt32(3)}/{r.GetInt32(4)}%",
                    Latitude = lat,
                    Longitude = lng
                });
            }
        }
        GridDocSos.ItemsSource = sosList;
    }

    private void GridDocPatients_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridDocPatients.SelectedItem is DoctorPatientItem item)
        {
            _selectedDocPatientId = item.PatientId;
            TxtThresholdHrMax.Text = item.HrMax.ToString();
            TxtThresholdSpo2Min.Text = item.SpO2Min.ToString();
            UpdateDoctorDetailPanel(item);
        }
    }

    private void UpdateDoctorDetailPanel(DoctorPatientItem pat)
    {
        TxtDocSelectedPatient.Text = $"Bệnh nhân: {pat.PatientName} ({pat.DeviceCode})";
        TxtDocPatientDisease.Text = $"Bệnh nền: {pat.ChronicDisease} | Người thân: {pat.EmergencyContactName} ({pat.EmergencyPhone})";
        TxtDocLiveVitals.Text = $"Nhịp tim: {pat.HeartRate} bpm | SpO2: {pat.SpO2} %";
        DrawEcgWaveform(CanvasDocEcg, LineDocEcg, pat.EcgJson);
    }

    private async void BtnSaveThresholds_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDocPatientId == 0) return;
        if (!int.TryParse(TxtThresholdHrMax.Text, out int hrMax) || !int.TryParse(TxtThresholdSpo2Min.Text, out int spo2Min))
            return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        using var cmd = new SqlCommand("sp_UpdatePatientThresholds", conn);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@PatientId", _selectedDocPatientId);
        cmd.Parameters.AddWithValue("@HrMaxThreshold", hrMax);
        cmd.Parameters.AddWithValue("@SpO2MinThreshold", spo2Min);
        await cmd.ExecuteNonQueryAsync();

        MessageBox.Show("Đã cập nhật ngưỡng cảnh báo cho bệnh nhân!");
    }

    // Mở vị trí GPS của thiết bị gửi SOS trên Google Maps
    private void BtnViewSosMap_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is DoctorSosItem sos)
        {
            if (sos.Latitude.HasValue && sos.Longitude.HasValue)
            {
                string latStr = sos.Latitude.Value.ToString(CultureInfo.InvariantCulture);
                string lngStr = sos.Longitude.Value.ToString(CultureInfo.InvariantCulture);
                string url = $"https://www.google.com/maps?q={latStr},{lngStr}";

                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show("Cảnh báo này không có dữ liệu tọa độ GPS!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }

    private async void BtnResolveSos_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is DoctorSosItem sos && _currentUser != null)
        {
            using var conn = new SqlConnection(SQL_CONN_STR);
            await conn.OpenAsync();

            using var cmd = new SqlCommand("sp_ResolveSosAlert", conn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@AlertId", sos.AlertId);
            cmd.Parameters.AddWithValue("@DoctorId", _currentUser.Id);
            cmd.Parameters.AddWithValue("@DoctorNote", "Bác sĩ đã tiếp nhận và liên hệ hỗ trợ khẩn cấp.");
            await cmd.ExecuteNonQueryAsync();

            await LoadDoctorDataAsync();
        }
    }

    // =========================================================================
    // 4. XỬ LÝ NGHIỆP VỤ BỆNH NHÂN (DÙNG VIEW & PROC)
    // =========================================================================
    private async Task LoadPatientProfileAsync()
    {
        if (_currentUser == null) return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        string sql = @"
            SELECT ISNULL(ChronicDisease, ''), ISNULL(EmergencyContactName, ''), ISNULL(EmergencyContactPhone, '')
            FROM PatientProfile
            WHERE PatientId = @pid";

        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@pid", _currentUser.Id);

        using var r = await cmd.ExecuteReaderAsync();
        if (await r.ReadAsync())
        {
            TxtPatChronicDisease.Text = r.GetString(0);
            TxtPatEmergencyName.Text = r.GetString(1);
            TxtPatEmergencyPhone.Text = r.GetString(2);
        }
        else
        {
            TxtPatChronicDisease.Clear();
            TxtPatEmergencyName.Clear();
            TxtPatEmergencyPhone.Clear();
        }
    }

    private async void BtnSavePatientProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_currentUser == null) return;

        string disease = TxtPatChronicDisease.Text.Trim();
        string contactName = TxtPatEmergencyName.Text.Trim();
        string contactPhone = TxtPatEmergencyPhone.Text.Trim();

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        using var cmd = new SqlCommand("sp_UpdatePatientProfile", conn);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@PatientId", _currentUser.Id);
        cmd.Parameters.AddWithValue("@ChronicDisease", string.IsNullOrEmpty(disease) ? DBNull.Value : disease);
        cmd.Parameters.AddWithValue("@EmergencyContactName", string.IsNullOrEmpty(contactName) ? DBNull.Value : contactName);
        cmd.Parameters.AddWithValue("@EmergencyContactPhone", string.IsNullOrEmpty(contactPhone) ? DBNull.Value : contactPhone);

        await cmd.ExecuteNonQueryAsync();
        MessageBox.Show("Đã cập nhật thông tin bệnh nền và liên hệ khẩn cấp!", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task LoadPatientDataAsync()
    {
        if (_currentUser == null) return;

        using var conn = new SqlConnection(SQL_CONN_STR);
        await conn.OpenAsync();

        string sql = "SELECT TOP 1 DeviceCode, BatteryLevel, HeartRate, SpO2, EcgSamples FROM vw_PatientLatestVitals WHERE PatientId = @pid";

        using (var cmd = new SqlCommand(sql, conn))
        {
            cmd.Parameters.AddWithValue("@pid", _currentUser.Id);
            using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync())
            {
                TxtPatDeviceInfo.Text = $"{r.GetString(0)} | Pin: {r.GetInt32(1)}%";
                TxtPatHr.Text = $"{r.GetInt32(2)} bpm";
                TxtPatSpo2.Text = $"{r.GetInt32(3)} %";
                DrawEcgWaveform(CanvasPatEcg, LinePatEcg, r.GetString(4));
            }
        }

        string sqlNote = @"
            SELECT TOP 1 s.DoctorNote, s.ResolvedAt
            FROM SosAlert s JOIN Device d ON s.DeviceId = d.Id
            WHERE d.PatientId = @pid AND s.DoctorNote IS NOT NULL
            ORDER BY s.ResolvedAt DESC";
        using (var cmd = new SqlCommand(sqlNote, conn))
        {
            cmd.Parameters.AddWithValue("@pid", _currentUser.Id);
            using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync())
            {
                TxtPatDoctorNote.Text = $"[{r.GetDateTime(1):HH:mm dd/MM}] {r.GetString(0)}";
            }
        }
    }

    // =========================================================================
    // HÀM VẼ SÓNG ĐIỆN TÂM ĐỒ ECG TRÊN WPF CANVAS
    // =========================================================================
    private static void DrawEcgWaveform(Canvas canvas, System.Windows.Shapes.Polyline polyline, string ecgJson)
    {
        try
        {
            int[] samples = JsonSerializer.Deserialize<int[]>(ecgJson) ?? Array.Empty<int>();
            if (samples.Length == 0 || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;

            var points = new PointCollection();
            double stepX = canvas.ActualWidth / Math.Max(1, samples.Length - 1);

            for (int i = 0; i < samples.Length; i++)
            {
                double normalized = Math.Clamp((samples[i] - 450.0) / 200.0, 0.0, 1.0);
                double y = canvas.ActualHeight - (normalized * canvas.ActualHeight * 0.8 + canvas.ActualHeight * 0.1);
                points.Add(new Point(i * stepX, y));
            }
            polyline.Points = points;
        }
        catch { }
    }
}

// =========================================================================
// CÁC CLASS MODEL HIỂN THỊ DỮ LIỆU (ĐẶT Ở CUỐI FILE)
// =========================================================================
public class UserAccount
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
}

public class AdminDeviceItem
{
    public int Id { get; set; }
    public string DeviceCode { get; set; } = "";
    public string PatientName { get; set; } = "";
    public int BatteryLevel { get; set; }
    public string LastSeen { get; set; } = "";
    public string ConnectionStatus { get; set; } = "";
}

public class AdminAssignmentItem
{
    public int Id { get; set; }
    public string DoctorName { get; set; } = "";
    public string PatientName { get; set; } = "";
    public string AssignedAt { get; set; } = "";
}

public class DoctorPatientItem
{
    public int PatientId { get; set; }
    public string PatientName { get; set; } = "";
    public string DeviceCode { get; set; } = "";
    public int BatteryLevel { get; set; }
    public int HeartRate { get; set; }
    public int SpO2 { get; set; }
    public string EcgJson { get; set; } = "[]";
    public string ChronicDisease { get; set; } = "";
    public string EmergencyContactName { get; set; } = "";
    public string EmergencyPhone { get; set; } = "";
    public int HrMax { get; set; }
    public int SpO2Min { get; set; }
}

public class DoctorSosItem
{
    public int AlertId { get; set; }
    public string PatientName { get; set; } = "";
    public string AlertType { get; set; } = "";
    public string VitalSummary { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public string LocationText => (Latitude.HasValue && Longitude.HasValue)
        ? $"{Latitude.Value:F4}, {Longitude.Value:F4}"
        : "Không có GPS";
}