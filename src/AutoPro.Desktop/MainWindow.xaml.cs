using System.Net.Http;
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

    public string? AccessToken { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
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
            var displayName = root.GetProperty("user").GetProperty("displayName").GetString();
            WelcomeText.Text = $"مرحباً، {displayName}";
            LoginPanel.Visibility = Visibility.Collapsed;
            SignedInPanel.Visibility = Visibility.Visible;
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

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError
            ? System.Windows.Media.Brushes.Firebrick
            : System.Windows.Media.Brushes.Gray;
    }

    private sealed record LoginPayload(string Email, string Password);
}
