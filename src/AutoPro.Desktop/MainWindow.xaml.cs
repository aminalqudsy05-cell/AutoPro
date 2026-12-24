using System.Collections.ObjectModel;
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
            (apiUri.Scheme != Uri.UriSchemeHttps && apiUri.Scheme != Uri.UriSchemeHttp))
        {
            ShowStatus("أدخل عنوان API صحيحاً يبدأ بـ https://.", isError: true);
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
                    vehicle.Make, vehicle.Model, vehicle.ModelYear, vehicle.Vin,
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
    private sealed record VehicleListResponse(List<VehicleApiItem> Items, int Page, int PageSize, int TotalCount);
    private sealed record VehicleApiItem(string Make, string Model, int ModelYear, string? Vin, int Status, decimal AskingPrice);
    private sealed record VehicleRow(string Make, string Model, int ModelYear, string? Vin, string StatusText, string AskingPrice);
}
