using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;

namespace AutoPro.Desktop;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private readonly ObservableCollection<VehicleRow> _vehicles = [];
    private Uri? _apiUri;

    public string? AccessToken { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        VehiclesGrid.ItemsSource = _vehicles;
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        var baseAddress = ApiUrlTextBox.Text.Trim().TrimEnd('/');
        var email = EmailTextBox.Text.Trim();
        var password = PasswordInput.Password;

        if (!Uri.TryCreate(baseAddress, UriKind.Absolute, out var apiUri) ||
            (apiUri.Scheme != Uri.UriSchemeHttps &&
             !(apiUri.Scheme == Uri.UriSchemeHttp && apiUri.IsLoopback)))
        {
            ShowStatus("يجب استخدام HTTPS، ويسمح بـ HTTP فقط عند الاتصال بخادم محلي على نفس الجهاز.", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            ShowStatus("يرجى إدخال البريد الإلكتروني وكلمة المرور.", isError: true);
            return;
        }

        LoginButton.IsEnabled = false;
        LoginButton.Content = "جارٍ التحقق...";
        ShowStatus("يتم الاتصال بالخادم والتحقق من بيانات الدخول...", isError: false);

        try
        {
            using var response = await Http.PostAsJsonAsync(
                new Uri(apiUri, "/api/auth/login"),
                new LoginPayload(email, password));

            if (!response.IsSuccessStatusCode)
            {
                ShowStatus(response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "بيانات الدخول غير صحيحة أو الحساب غير نشط.",
                    System.Net.HttpStatusCode.NotFound => "مسار تسجيل الدخول غير موجود على الخادم.",
                    _ => $"تعذر تسجيل الدخول. رمز الاستجابة: {(int)response.StatusCode}."
                }, isError: true);
                return;
            }

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(stream);
            var root = document.RootElement;

            if (!root.TryGetProperty("accessToken", out var tokenElement) ||
                string.IsNullOrWhiteSpace(tokenElement.GetString()))
            {
                ShowStatus("استجابة الخادم لا تحتوي على رمز دخول صالح.", isError: true);
                return;
            }

            AccessToken = tokenElement.GetString();
            _apiUri = apiUri;
            Http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", AccessToken);

            var displayName = root.GetProperty("user").GetProperty("displayName").GetString();
            WelcomeText.Text = $"مرحباً، {displayName}";
            LoginPanel.Visibility = Visibility.Collapsed;
            SignedInPanel.Visibility = Visibility.Visible;
            await LoadVehiclesAsync();
        }
        catch (HttpRequestException)
        {
            ShowStatus("تعذر الاتصال بالخادم. تحقق من تشغيل API وعنوانه واتصال الشبكة.", isError: true);
        }
        catch (TaskCanceledException)
        {
            ShowStatus("انتهت مهلة الاتصال بالخادم. حاول مرة أخرى.", isError: true);
        }
        catch (JsonException)
        {
            ShowStatus("تعذر قراءة استجابة الخادم. تحقق من إصدار API.", isError: true);
        }
        finally
        {
            LoginButton.IsEnabled = true;
            LoginButton.Content = "دخول";
        }
    }




    private void ReportsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_apiUri is null || string.IsNullOrWhiteSpace(AccessToken))
        {
            InventoryStatusText.Text = "يرجى تسجيل الدخول أولاً.";
            return;
        }

        var window = new ReportsWindow(_apiUri, AccessToken) { Owner = this };
        window.ShowDialog();
    }

    private void AccountingButton_Click(object sender, RoutedEventArgs e)
    {
        if (_apiUri is null || string.IsNullOrWhiteSpace(AccessToken))
        {
            InventoryStatusText.Text = "يرجى تسجيل الدخول أولاً.";
            return;
        }

        var window = new AccountingWindow(_apiUri, AccessToken) { Owner = this };
        window.ShowDialog();
    }

    private void LifecycleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_apiUri is null || string.IsNullOrWhiteSpace(AccessToken))
        {
            InventoryStatusText.Text = "يرجى تسجيل الدخول أولاً.";
            return;
        }

        var window = new LifecycleWindow(_apiUri, AccessToken) { Owner = this };
        window.ShowDialog();
    }

    private void CommerceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_apiUri is null || string.IsNullOrWhiteSpace(AccessToken))
        {
            InventoryStatusText.Text = "يرجى تسجيل الدخول أولاً.";
            return;
        }

        var window = new CommerceWindow(_apiUri, AccessToken) { Owner = this };
        window.ShowDialog();
    }

    private async void UploadVehicleImageButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehiclesGrid.SelectedItem is not VehicleRow selected || _apiUri is null)
        {
            InventoryStatusText.Text = "حدد سيارة من القائمة أولاً.";
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختر صورة السيارة",
            Filter = "صور مدعومة|*.jpg;*.jpeg;*.png;*.webp",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        var contentType = Path.GetExtension(dialog.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        if (contentType is null)
        {
            InventoryStatusText.Text = "صيغة الصورة غير مدعومة.";
            return;
        }

        InventoryStatusText.Text = "جارٍ رفع صورة السيارة...";
        try
        {
            await using var fileStream = File.OpenRead(dialog.FileName);
            using var multipart = new MultipartFormDataContent();
            using var fileContent = new StreamContent(fileStream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", Path.GetFileName(dialog.FileName));

            using var response = await Http.PostAsync(
                new Uri(_apiUri, $"/api/vehicles/{selected.Id}/images"), multipart);

            InventoryStatusText.Text = response.IsSuccessStatusCode
                ? "تم رفع صورة السيارة بنجاح."
                : response.StatusCode == System.Net.HttpStatusCode.Forbidden
                    ? "رفع الصور متاح للمدير ومدير المخزون فقط."
                    : $"تعذر رفع الصورة. رمز الاستجابة: {(int)response.StatusCode}.";
        }
        catch (HttpRequestException)
        {
            InventoryStatusText.Text = "تعذر الاتصال بالخادم أثناء رفع الصورة.";
        }
        catch (TaskCanceledException)
        {
            InventoryStatusText.Text = "انتهت مهلة رفع الصورة.";
        }
    }

    private async void EditVehicleButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehiclesGrid.SelectedItem is not VehicleRow selected || _apiUri is null)
        {
            InventoryStatusText.Text = "حدد سيارة من القائمة أولاً.";
            return;
        }

        try
        {
            using var response = await Http.GetAsync(new Uri(_apiUri, $"/api/vehicles/{selected.Id}"));
            if (!response.IsSuccessStatusCode)
            {
                InventoryStatusText.Text = $"تعذر تحميل بيانات السيارة. رمز الاستجابة: {(int)response.StatusCode}.";
                return;
            }

            var details = await response.Content.ReadFromJsonAsync<VehicleDetailsResponse>();
            if (details is null) return;
            var draft = new VehicleDraft(details.Make, details.Model, details.ModelYear,
                details.Condition, details.PurchasePrice, details.AskingPrice, details.Vin,
                details.PlateNumber, details.Color, details.MileageKm, details.Notes);
            var editor = new VehicleEditorWindow(draft) { Owner = this };
            if (editor.ShowDialog() != true || editor.Draft is null) return;

            using var update = await Http.PutAsJsonAsync(new Uri(_apiUri, $"/api/vehicles/{selected.Id}"), editor.Draft);
            if (update.IsSuccessStatusCode)
            {
                InventoryStatusText.Text = "تم تحديث بيانات السيارة.";
                await LoadVehiclesAsync(VehicleSearchTextBox.Text.Trim());
            }
            else
            {
                InventoryStatusText.Text = $"تعذر تحديث السيارة. رمز الاستجابة: {(int)update.StatusCode}.";
            }
        }
        catch (HttpRequestException)
        {
            InventoryStatusText.Text = "تعذر الاتصال بالخادم أثناء تعديل السيارة.";
        }
        catch (TaskCanceledException)
        {
            InventoryStatusText.Text = "انتهت مهلة تعديل السيارة.";
        }
        catch (JsonException)
        {
            InventoryStatusText.Text = "تعذر قراءة بيانات السيارة من الخادم.";
        }
    }

    private async void ChangeVehicleStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehiclesGrid.SelectedItem is not VehicleRow selected || _apiUri is null)
        {
            InventoryStatusText.Text = "حدد سيارة من القائمة أولاً.";
            return;
        }

        if (VehicleStatusComboBox.SelectedItem is not System.Windows.Controls.ComboBoxItem item ||
            item.Tag is not string value || !int.TryParse(value, out var status))
        {
            InventoryStatusText.Text = "اختر حالة صحيحة للسيارة.";
            return;
        }

        try
        {
            using var response = await Http.PatchAsJsonAsync(
                new Uri(_apiUri, $"/api/vehicles/{selected.Id}/status"),
                new VehicleStatusPayload(status));
            if (response.IsSuccessStatusCode)
            {
                InventoryStatusText.Text = "تم تغيير حالة السيارة.";
                await LoadVehiclesAsync(VehicleSearchTextBox.Text.Trim());
            }
            else
            {
                InventoryStatusText.Text = $"تعذر تغيير الحالة. رمز الاستجابة: {(int)response.StatusCode}.";
            }
        }
        catch (HttpRequestException)
        {
            InventoryStatusText.Text = "تعذر الاتصال بالخادم أثناء تغيير الحالة.";
        }
        catch (TaskCanceledException)
        {
            InventoryStatusText.Text = "انتهت مهلة تغيير الحالة.";
        }
    }

    private async void AddVehicleButton_Click(object sender, RoutedEventArgs e)
    {
        var editor = new VehicleEditorWindow { Owner = this };
        if (editor.ShowDialog() != true || editor.Draft is null || _apiUri is null)
            return;

        InventoryStatusText.Text = "جارٍ حفظ السيارة...";
        try
        {
            using var response = await Http.PostAsJsonAsync(new Uri(_apiUri, "/api/vehicles"), editor.Draft);
            if (response.IsSuccessStatusCode)
            {
                InventoryStatusText.Text = "تمت إضافة السيارة بنجاح.";
                await LoadVehiclesAsync(VehicleSearchTextBox.Text.Trim());
                return;
            }

            var message = response.StatusCode switch
            {
                System.Net.HttpStatusCode.Conflict => "رقم الهيكل مسجل مسبقاً أو توجد بيانات متعارضة.",
                System.Net.HttpStatusCode.Unauthorized => "انتهت صلاحية الجلسة. سجل الدخول مرة أخرى.",
                System.Net.HttpStatusCode.Forbidden => "ليس لديك صلاحية إضافة السيارات.",
                _ => $"تعذر حفظ السيارة. رمز الاستجابة: {(int)response.StatusCode}."
            };
            InventoryStatusText.Text = message;
        }
        catch (HttpRequestException)
        {
            InventoryStatusText.Text = "تعذر الاتصال بالخادم أثناء حفظ السيارة.";
        }
        catch (TaskCanceledException)
        {
            InventoryStatusText.Text = "انتهت مهلة حفظ السيارة.";
        }
    }

    private async void RefreshVehiclesButton_Click(object sender, RoutedEventArgs e) =>
        await LoadVehiclesAsync();

    private async void SearchVehiclesButton_Click(object sender, RoutedEventArgs e) =>
        await LoadVehiclesAsync(VehicleSearchTextBox.Text.Trim());

    private async Task LoadVehiclesAsync(string? search = null)
    {
        if (_apiUri is null || string.IsNullOrWhiteSpace(AccessToken))
            return;

        InventoryStatusText.Text = "جارٍ تحميل السيارات...";
        try
        {
            var query = "/api/vehicles?page=1&pageSize=100";
            if (!string.IsNullOrWhiteSpace(search))
                query += $"&search={Uri.EscapeDataString(search)}";

            using var response = await Http.GetAsync(new Uri(_apiUri, query));
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                InventoryStatusText.Text = "انتهت صلاحية الجلسة. يرجى تسجيل الدخول مرة أخرى.";
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                InventoryStatusText.Text = $"تعذر تحميل المخزون. رمز الاستجابة: {(int)response.StatusCode}.";
                return;
            }

            await using var stream = await response.Content.ReadAsStreamAsync();
            var result = await JsonSerializer.DeserializeAsync<VehicleListResponse>(
                stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            _vehicles.Clear();
            foreach (var vehicle in result?.Items ?? [])
                _vehicles.Add(new VehicleRow(
                    vehicle.Id, vehicle.Make, vehicle.Model, vehicle.ModelYear, vehicle.Vin,
                    StatusArabic(vehicle.Status), vehicle.AskingPrice.ToString("N2")));

            InventoryStatusText.Text = $"عدد السيارات المعروضة: {_vehicles.Count}";
        }
        catch (HttpRequestException)
        {
            InventoryStatusText.Text = "تعذر الاتصال بالخادم أثناء تحميل المخزون.";
        }
        catch (TaskCanceledException)
        {
            InventoryStatusText.Text = "انتهت مهلة تحميل المخزون.";
        }
        catch (JsonException)
        {
            InventoryStatusText.Text = "استجابة المخزون غير متوافقة مع إصدار التطبيق.";
        }
    }

    private static string StatusArabic(int status) => status switch
    {
        1 => "متاحة",
        2 => "محجوزة",
        3 => "مباعة",
        4 => "صيانة",
        _ => "غير معروفة"
    };

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError
            ? System.Windows.Media.Brushes.Firebrick
            : System.Windows.Media.Brushes.Gray;
    }

    private sealed record LoginPayload(string Email, string Password);
    private sealed record VehicleStatusPayload(int Status);
    private sealed record VehicleListResponse(List<VehicleApiItem> Items, int Page, int PageSize, int TotalCount);
    private sealed record VehicleApiItem(Guid Id, string Make, string Model, int ModelYear, string? Vin, int Status, decimal AskingPrice);
    private sealed record VehicleDetailsResponse(Guid Id, string Make, string Model, int ModelYear,
        string? Vin, string? PlateNumber, string? Color, int MileageKm, int Condition,
        int Status, decimal PurchasePrice, decimal AskingPrice, string? Notes,
        DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
    private sealed record VehicleRow(Guid Id, string Make, string Model, int ModelYear, string? Vin, string StatusText, string AskingPrice);
}
