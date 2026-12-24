using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace AutoPro.Desktop;

public partial class ReportsWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly Uri _apiUri;
    private JsonElement _rows;
    private string _reportName = "التقرير";

    public ReportsWindow(Uri apiUri, string accessToken)
    {
        InitializeComponent();
        _apiUri = apiUri;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        FromDatePicker.SelectedDate = DateTime.Today.AddMonths(-1);
        ToDatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadReportAsync("summary", "ملخص");
    }

    private async void Summary_Click(object sender, RoutedEventArgs e) => await LoadReportAsync("summary", "ملخص");
    private async void Sales_Click(object sender, RoutedEventArgs e) => await LoadReportAsync("sales", "المبيعات");
    private async void Purchases_Click(object sender, RoutedEventArgs e) => await LoadReportAsync("purchases", "المشتريات");
    private async void Inventory_Click(object sender, RoutedEventArgs e) => await LoadReportAsync("inventory", "المخزون");
    private async void Ledger_Click(object sender, RoutedEventArgs e) => await LoadReportAsync("ledger", "دفتر الأستاذ");

    private async Task LoadReportAsync(string endpoint, string title)
    {
        StatusText.Text = "جارٍ تحميل التقرير...";
        try
        {
            var query = endpoint == "inventory" ? "" : BuildDateQuery();
            using var response = await _http.GetAsync(new Uri(_apiUri, $"/api/reports/{endpoint}{query}"));
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = $"تعذر تحميل التقرير. رمز الاستجابة: {(int)response.StatusCode}.";
                return;
            }
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            _reportName = title;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items))
                _rows = items.Clone();
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("entries", out var entries))
                _rows = entries.Clone();
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("accounts", out var accounts))
                _rows = accounts.Clone();
            else
                _rows = JsonSerializer.SerializeToElement(new[] { root });
            ReportGrid.ItemsSource = ToRows(_rows);
            StatusText.Text = $"تم تحميل تقرير {title}. عدد السجلات: {ReportGrid.Items.Count}.";
        }
        catch (HttpRequestException) { StatusText.Text = "تعذر الاتصال بالخادم."; }
        catch (TaskCanceledException) { StatusText.Text = "انتهت مهلة تحميل التقرير."; }
        catch (JsonException) { StatusText.Text = "تعذر قراءة بيانات التقرير."; }
    }

    private string BuildDateQuery()
    {
        var parts = new List<string>();
        if (FromDatePicker.SelectedDate is DateTime from)
            parts.Add("from=" + Uri.EscapeDataString(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        if (ToDatePicker.SelectedDate is DateTime to)
            parts.Add("to=" + Uri.EscapeDataString(to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
    }

    private static List<Dictionary<string, object?>> ToRows(JsonElement array)
    {
        var result = new List<Dictionary<string, object?>>();
        if (array.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<string, object?>();
            foreach (var property in item.EnumerateObject())
                row[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number when property.Value.TryGetDecimal(out var number) => number,
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null => null,
                    _ => property.Value.ToString()
                };
            result.Add(row);
        }
        return result;
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.ValueKind != JsonValueKind.Array || _rows.GetArrayLength() == 0)
        {
            StatusText.Text = "لا توجد بيانات لتصديرها.";
            return;
        }
        var first = _rows[0];
        if (first.ValueKind != JsonValueKind.Object) return;
        var columns = first.EnumerateObject().Select(x => x.Name).ToArray();
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", columns.Select(EscapeCsv)));
        foreach (var row in _rows.EnumerateArray())
            builder.AppendLine(string.Join(",", columns.Select(c => EscapeCsv(row.TryGetProperty(c, out var value) ? value.ToString() : ""))));
        var dialog = new SaveFileDialog { FileName = $"AUTO-PRO-{_reportName}-{DateTime.Now:yyyyMMdd}.csv", Filter = "CSV Excel (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        File.WriteAllText(dialog.FileName, "\uFEFF" + builder, new UTF8Encoding(true));
        StatusText.Text = "تم تصدير الملف بصيغة CSV المتوافقة مع Excel.";
    }

    private static string EscapeCsv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (ReportGrid.Items.Count == 0) { StatusText.Text = "لا توجد بيانات للطباعة."; return; }
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() == true)
        {
            dialog.PrintVisual(ReportGrid, $"AUTO PRO - {_reportName}");
            StatusText.Text = "تم إرسال التقرير إلى الطابعة. يمكنك اختيار Microsoft Print to PDF لحفظه PDF.";
        }
    }
}