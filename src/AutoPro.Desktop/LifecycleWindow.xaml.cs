using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;

namespace AutoPro.Desktop;

public partial class LifecycleWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly Uri _apiUri;
    private List<CustomerDto> _customers = [];
    private List<VehicleDto> _vehicles = [];
    private List<SaleDto> _sales = [];

    public LifecycleWindow(Uri apiUri, string accessToken)
    {
        InitializeComponent();
        _apiUri = apiUri;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        ReservationExpiryPicker.SelectedDate = DateTime.Today.AddDays(7);
    }

    private async void LifecycleWindow_Loaded(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async Task RefreshAllAsync()
    {
        try
        {
            _customers = await _http.GetFromJsonAsync<List<CustomerDto>>(new Uri(_apiUri, "/api/customers")) ?? [];
            var vehicleResult = await _http.GetFromJsonAsync<VehicleListDto>(new Uri(_apiUri, "/api/vehicles?page=1&pageSize=100"));
            _vehicles = vehicleResult?.Items ?? [];
            _sales = await _http.GetFromJsonAsync<List<SaleDto>>(new Uri(_apiUri, "/api/sales")) ?? [];
            var available = _vehicles.Where(x => x.Status == 1).ToList();
            ReservationCustomerBox.ItemsSource = _customers;
            ReservationVehicleBox.ItemsSource = available;
            ContractSaleBox.ItemsSource = _sales.Where(x => x.Status == 2).ToList();
            ReturnSaleBox.ItemsSource = _sales.Where(x => x.Status == 2).ToList();
            await RefreshListsAsync();
            SetStatus("تم تحديث بيانات الحجوزات والعقود والمرتجعات.");
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم. تحقق من تسجيل الدخول."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة تحميل البيانات."); }
        catch (JsonException) { SetStatus("استجابة الخادم غير متوافقة مع إصدار التطبيق."); }
    }

    private async Task RefreshListsAsync()
    {
        var customerNames = _customers.ToDictionary(x => x.Id, x => x.Name);
        var vehicleNames = _vehicles.ToDictionary(x => x.Id, x => x.DisplayName);
        var reservations = await _http.GetFromJsonAsync<List<ReservationDto>>(new Uri(_apiUri, "/api/reservations")) ?? [];
        ReservationsGrid.ItemsSource = reservations.Select(x => new ReservationRow(x.Id,
            customerNames.GetValueOrDefault(x.CustomerId, x.CustomerId.ToString()),
            vehicleNames.GetValueOrDefault(x.VehicleId, x.VehicleId.ToString()),
            x.ExpiresAtUtc, x.DepositAmount, ReservationStatusText(x.Status))).ToList();

        var contracts = await _http.GetFromJsonAsync<List<ContractDto>>(new Uri(_apiUri, "/api/contracts")) ?? [];
        ContractsGrid.ItemsSource = contracts.Select(x => new ContractRow(x.Id, x.SaleId, x.Number,
            ContractStatusText(x.Status), x.SignedAtUtc)).ToList();

        var returns = await _http.GetFromJsonAsync<List<ReturnDto>>(new Uri(_apiUri, "/api/returns")) ?? [];
        ReturnsGrid.ItemsSource = returns.Select(x => new ReturnRow(x.Id, x.SaleId, x.RefundAmount, x.RetainedAmount,
            x.Reason, ReturnStatusText(x.Status))).ToList();
    }

    private async void CreateReservation_Click(object sender, RoutedEventArgs e)
    {
        if (ReservationCustomerBox.SelectedItem is not CustomerDto customer ||
            ReservationVehicleBox.SelectedItem is not VehicleDto vehicle ||
            ReservationExpiryPicker.SelectedDate is not DateTime expiry ||
            !TryMoney(ReservationDepositBox.Text, out var deposit) || deposit < 0)
        { SetStatus("اختر العميل والسيارة وتاريخ الانتهاء وأدخل عربوناً صحيحاً."); return; }
        await WriteAsync("/api/reservations", new ReservationRequest(customer.Id, vehicle.Id,
            expiry.Date.AddDays(1).ToUniversalTime(), deposit, null), "تم إنشاء الحجز وحجز السيارة.");
    }

    private async void ConfirmReservation_Click(object sender, RoutedEventArgs e) => await ReservationActionAsync("confirm", "تم تأكيد الحجز.");
    private async void CancelReservation_Click(object sender, RoutedEventArgs e) => await ReservationActionAsync("cancel", "تم إلغاء الحجز وإتاحة السيارة.");
    private async void ExpireReservation_Click(object sender, RoutedEventArgs e) => await ReservationActionAsync("expire", "تم إنهاء الحجز المنتهي وإتاحة السيارة.");

    private async Task ReservationActionAsync(string action, string success)
    {
        if (ReservationsGrid.SelectedItem is not ReservationRow selected) { SetStatus("حدد حجزاً أولاً."); return; }
        await ActionAsync($"/api/reservations/{selected.Id}/{action}", success);
    }

    private async void CompleteReservation_Click(object sender, RoutedEventArgs e)
    {
        if (ReservationsGrid.SelectedItem is not ReservationRow selected ||
            !TryMoney(ReservationSaleAmountBox.Text, out var amount) || amount <= 0)
        { SetStatus("حدد حجزاً مؤكداً وأدخل سعر البيع."); return; }
        await WriteAsync($"/api/reservations/{selected.Id}/complete-sale",
            new CompleteSaleRequest(amount, null), "تم إتمام البيع وإصدار الفاتورة.");
    }

    private async void CreateContract_Click(object sender, RoutedEventArgs e)
    {
        if (ContractSaleBox.SelectedItem is not SaleDto sale ||
            string.IsNullOrWhiteSpace(ContractNumberBox.Text) ||
            string.IsNullOrWhiteSpace(ContractTermsBox.Text))
        { SetStatus("اختر عملية بيع مؤكدة وأدخل رقم العقد وشروطه."); return; }
        await WriteAsync("/api/contracts", new ContractRequest(sale.Id, ContractNumberBox.Text.Trim(), ContractTermsBox.Text.Trim()),
            "تم إنشاء مسودة العقد.");
        ContractNumberBox.Clear(); ContractTermsBox.Clear();
    }

    private async void SignContract_Click(object sender, RoutedEventArgs e)
    {
        if (ContractsGrid.SelectedItem is not ContractRow selected) { SetStatus("حدد عقداً أولاً."); return; }
        await ActionAsync($"/api/contracts/{selected.Id}/sign", "تم توقيع العقد.");
    }

    private async void CreateReturn_Click(object sender, RoutedEventArgs e)
    {
        if (ReturnSaleBox.SelectedItem is not SaleDto sale ||
            !TryMoney(ReturnAmountBox.Text, out var amount) || amount <= 0 ||
            string.IsNullOrWhiteSpace(ReturnReasonBox.Text))
        { SetStatus("اختر عملية بيع مؤكدة وأدخل مبلغ الاسترداد وسبب الإرجاع."); return; }
        await WriteAsync("/api/returns", new ReturnRequest(sale.Id, amount, ReturnReasonBox.Text.Trim()),
            "تم تسجيل طلب الإرجاع.");
        ReturnAmountBox.Clear(); ReturnReasonBox.Clear();
    }

    private async void ApproveReturn_Click(object sender, RoutedEventArgs e)
    {
        if (ReturnsGrid.SelectedItem is not ReturnRow selected) { SetStatus("حدد طلب إرجاع أولاً."); return; }
        await ActionAsync($"/api/returns/{selected.Id}/approve", "تم اعتماد الإرجاع وتسجيل الاسترداد ووضع السيارة في الصيانة.");
    }

    private async void RejectReturn_Click(object sender, RoutedEventArgs e)
    {
        if (ReturnsGrid.SelectedItem is not ReturnRow selected) { SetStatus("حدد طلب إرجاع أولاً."); return; }
        await ActionAsync($"/api/returns/{selected.Id}/reject", "تم رفض طلب الإرجاع.");
    }

    private async Task ActionAsync(string path, string success)
    {
        try
        {
            using var response = await _http.PostAsync(new Uri(_apiUri, path), null);
            if (!response.IsSuccessStatusCode) { SetStatus(await ErrorAsync(response)); return; }
            await RefreshAllAsync(); SetStatus(success);
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم لتنفيذ العملية."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة تنفيذ العملية."); }
    }

    private async Task WriteAsync<T>(string path, T request, string success)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_apiUri, path), request);
            if (!response.IsSuccessStatusCode) { SetStatus(await ErrorAsync(response)); return; }
            await RefreshAllAsync(); SetStatus(success);
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم أثناء الحفظ."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة حفظ البيانات."); }
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) return "ليس لديك صلاحية؛ يلزم دور مدير النظام أو مدير المخزون.";
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return "انتهت صلاحية الجلسة. سجل الدخول مرة أخرى.";
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return "تعارض في حالة السيارة أو الحجز أو الفاتورة. " + body;
        return $"تعذر تنفيذ العملية (HTTP {(int)response.StatusCode}). {body}";
    }

    private void SetStatus(string message) => LifecycleStatusText.Text = message;
    private static bool TryMoney(string value, out decimal amount) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    private static string ReservationStatusText(int status) => status switch { 1 => "قيد الانتظار", 2 => "مؤكد", 3 => "مكتمل", 4 => "ملغى", 5 => "منتهي", _ => "غير معروف" };
    private static string ContractStatusText(int status) => status switch { 1 => "مسودة", 2 => "موقع", 3 => "ملغى", _ => "غير معروف" };
    private static string ReturnStatusText(int status) => status switch { 1 => "قيد المراجعة", 2 => "معتمد", 3 => "مرفوض", _ => "غير معروف" };

    private sealed record CustomerDto(Guid Id, string Name);
    private sealed record VehicleListDto(List<VehicleDto> Items);
    private sealed record VehicleDto(Guid Id, string Make, string Model, int ModelYear, int Status)
    { public string DisplayName => $"{Make} {Model} ({ModelYear})"; }
    private sealed record SaleDto(Guid Id, Guid VehicleId, decimal Amount, int Status)
    { public string DisplayName => $"{Id.ToString()[..8]} - {Amount:N2}"; }
    private sealed record ReservationDto(Guid Id, Guid CustomerId, Guid VehicleId, DateTime ExpiresAtUtc, decimal DepositAmount, int Status);
    private sealed record ContractDto(Guid Id, Guid SaleId, string Number, int Status, DateTime? SignedAtUtc);
    private sealed record ReturnDto(Guid Id, Guid SaleId, decimal RefundAmount, decimal RetainedAmount, string Reason, int Status);
    private sealed record ReservationRequest(Guid CustomerId, Guid VehicleId, DateTime ExpiresAtUtc, decimal DepositAmount, string? Notes);
    private sealed record CompleteSaleRequest(decimal Amount, string? Notes);
    private sealed record ContractRequest(Guid SaleId, string Number, string Terms);
    private sealed record ReturnRequest(Guid SaleId, decimal RefundAmount, string Reason);
    private sealed record ReservationRow(Guid Id, string CustomerName, string VehicleName, DateTime ExpiresAtUtc, decimal DepositAmount, string StatusText);
    private sealed record ContractRow(Guid Id, Guid SaleId, string Number, string StatusText, DateTime? SignedAtUtc);
    private sealed record ReturnRow(Guid Id, Guid SaleId, decimal RefundAmount, decimal RetainedAmount, string Reason, string StatusText);
}
