using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace AutoPro.Desktop;

public partial class AccountingWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly Uri _apiUri;
    private List<AccountDto> _accounts = [];
    private List<InvoiceDto> _invoices = [];

    public AccountingWindow(Uri apiUri, string accessToken)
    {
        InitializeComponent();
        _apiUri = apiUri;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        FirstDuePicker.SelectedDate = DateTime.Today.AddMonths(1);
    }

    private async void AccountingWindow_Loaded(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async Task RefreshAllAsync()
    {
        try
        {
            _accounts = await _http.GetFromJsonAsync<List<AccountDto>>(new Uri(_apiUri, "/api/accounts")) ?? [];
            _invoices = await _http.GetFromJsonAsync<List<InvoiceDto>>(new Uri(_apiUri, "/api/invoices")) ?? [];
            AccountsGrid.ItemsSource = _accounts.Select(x => new AccountRow(x.Id, x.Code, x.Name, AccountTypeText(x.Type), x.IsActive)).ToList();
            var active = _accounts.Where(x => x.IsActive).ToList();
            CashboxAccountBox.ItemsSource = active.Where(x => x.Type == 1).ToList();
            DebitAccountBox.ItemsSource = active;
            CreditAccountBox.ItemsSource = active;
            InvoiceBox.ItemsSource = _invoices.Where(x => x.Balance > 0).ToList();
            await RefreshListsAsync();
            SetStatus("تم تحديث الحسابات والصناديق والقيود وخطط الأقساط.");
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم. تحقق من تسجيل الدخول."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة تحميل البيانات المالية."); }
        catch (JsonException) { SetStatus("استجابة الخادم غير متوافقة مع إصدار التطبيق."); }
    }

    private async Task RefreshListsAsync()
    {
        var cashboxes = await _http.GetFromJsonAsync<List<CashboxDto>>(new Uri(_apiUri, "/api/cashboxes")) ?? [];
        var cashboxRows = new List<CashboxRow>();
        foreach (var item in cashboxes)
        {
            var balance = await _http.GetFromJsonAsync<CashboxBalanceDto>(new Uri(_apiUri, $"/api/cashboxes/{item.Id}/balance"));
            cashboxRows.Add(new CashboxRow(item.Id, item.Name, item.CurrencyCode, balance?.Balance ?? 0m));
        }
        CashboxesGrid.ItemsSource = cashboxRows;

        var entries = await _http.GetFromJsonAsync<List<JournalDto>>(new Uri(_apiUri, "/api/journal-entries")) ?? [];
        JournalGrid.ItemsSource = entries.Select(x => new JournalRow(x.Id, x.Number, x.Description, x.DebitTotal,
            x.CreditTotal, x.Status == 2 ? "مرحّل" : "مسودة", x.EntryDateUtc)).ToList();

        var plans = await _http.GetFromJsonAsync<List<PlanDto>>(new Uri(_apiUri, "/api/installment-plans")) ?? [];
        PlansGrid.ItemsSource = plans.Select(x => new PlanRow(x.Id, x.InvoiceId, x.TotalAmount,
            x.PaidAmount, x.Balance, x.Status == 1 ? "نشطة" : x.Status == 2 ? "مكتملة" : "ملغاة")).ToList();
    }

    private async void CreateAccount_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AccountCodeBox.Text) || string.IsNullOrWhiteSpace(AccountNameBox.Text) ||
            AccountTypeBox.SelectedItem is not ComboBoxItem item || !int.TryParse(item.Tag?.ToString(), out var type))
        { SetStatus("أدخل رمز الحساب واسمه واختر نوعه."); return; }
        await WriteAsync("/api/accounts", new AccountRequest(AccountCodeBox.Text.Trim(), AccountNameBox.Text.Trim(), type),
            "تم إنشاء الحساب.");
        AccountCodeBox.Clear(); AccountNameBox.Clear();
    }

    private async void CreateCashbox_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CashboxNameBox.Text) || CashboxAccountBox.SelectedItem is not AccountDto account)
        { SetStatus("أدخل اسم الصندوق واختر حساب الأصول المرتبط به."); return; }
        await WriteAsync("/api/cashboxes", new CashboxRequest(CashboxNameBox.Text.Trim(), account.Id, "YER"), "تم إنشاء الصندوق.");
        CashboxNameBox.Clear();
    }

    private async void PostJournal_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(JournalNumberBox.Text) || string.IsNullOrWhiteSpace(JournalDescriptionBox.Text) ||
            DebitAccountBox.SelectedItem is not AccountDto debit || CreditAccountBox.SelectedItem is not AccountDto credit ||
            debit.Id == credit.Id || !TryMoney(JournalAmountBox.Text, out var amount) || amount <= 0)
        { SetStatus("أدخل بيانات القيد واختر حسابين مختلفين ومبلغاً صحيحاً."); return; }
        var request = new JournalRequest(JournalNumberBox.Text.Trim(), JournalDescriptionBox.Text.Trim(), DateTime.UtcNow,
        [
            new JournalLineRequest(debit.Id, amount, 0m, "مدين"),
            new JournalLineRequest(credit.Id, 0m, amount, "دائن")
        ]);
        await WriteAsync("/api/journal-entries", request, "تم ترحيل القيد المتوازن.");
        JournalNumberBox.Clear(); JournalDescriptionBox.Clear(); JournalAmountBox.Clear();
    }

    private async void CreatePlan_Click(object sender, RoutedEventArgs e)
    {
        if (InvoiceBox.SelectedItem is not InvoiceDto invoice ||
            !int.TryParse(InstallmentCountBox.Text, out var count) ||
            FirstDuePicker.SelectedDate is not DateTime due)
        { SetStatus("اختر فاتورة وأدخل عدد الأقساط وتاريخ أول استحقاق."); return; }
        await WriteAsync($"/api/invoices/{invoice.Id}/installment-plans",
            new PlanRequest(count, due.Date.AddDays(1).ToUniversalTime()), "تم إنشاء خطة الأقساط.");
    }

    private async void PayInstallment_Click(object sender, RoutedEventArgs e)
    {
        if (PlansGrid.SelectedItem is not PlanRow plan || !TryMoney(InstallmentPaymentBox.Text, out var amount) || amount <= 0)
        { SetStatus("حدد خطة أقساط وأدخل مبلغ دفعة صحيحاً."); return; }
        await WriteAsync($"/api/installment-plans/{plan.Id}/payments", new InstallmentPaymentRequest(amount, "Cash"),
            "تم تسجيل الدفعة وتحديث الأقساط والفاتورة.");
        InstallmentPaymentBox.Clear();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async Task WriteAsync<T>(string path, T payload, string success)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_apiUri, path), payload);
            if (!response.IsSuccessStatusCode) { SetStatus(await ErrorAsync(response)); return; }
            await RefreshAllAsync(); SetStatus(success);
        }
        catch (HttpRequestException) { SetStatus("تعذر الاتصال بالخادم أثناء الحفظ."); }
        catch (TaskCanceledException) { SetStatus("انتهت مهلة تنفيذ العملية."); }
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) return "ليس لديك صلاحية؛ يلزم دور مدير النظام أو مدير المخزون.";
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return "انتهت صلاحية الجلسة. سجل الدخول مرة أخرى.";
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return "تعارض في الحساب أو الرصيد أو رقم المستند. " + body;
        return $"تعذر تنفيذ العملية (HTTP {(int)response.StatusCode}). {body}";
    }

    private void SetStatus(string message) => AccountingStatusText.Text = message;
    private static bool TryMoney(string value, out decimal amount) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    private static string AccountTypeText(int type) => type switch { 1 => "أصول", 2 => "التزامات", 3 => "حقوق ملكية", 4 => "إيرادات", 5 => "مصروفات", _ => "غير معروف" };

    private sealed record AccountDto(Guid Id, string Code, string Name, int Type, bool IsActive)
    { public string DisplayName => $"{Code} - {Name}"; }
    private sealed record InvoiceDto(Guid Id, string Number, decimal TotalAmount, decimal PaidAmount, decimal Balance)
    { public string DisplayName => $"{Number} - المتبقي {Balance:N2}"; }
    private sealed record CashboxDto(Guid Id, string Name, Guid LedgerAccountId, string CurrencyCode, bool IsActive);
    private sealed record CashboxBalanceDto(decimal Balance);
    private sealed record JournalDto(Guid Id, string Number, string Description, DateTime EntryDateUtc, int Status, decimal DebitTotal, decimal CreditTotal);
    private sealed record PlanDto(Guid Id, Guid InvoiceId, decimal TotalAmount, int Status, decimal PaidAmount, decimal Balance);
    private sealed record AccountRequest(string Code, string Name, int Type);
    private sealed record CashboxRequest(string Name, Guid LedgerAccountId, string CurrencyCode);
    private sealed record JournalLineRequest(Guid LedgerAccountId, decimal Debit, decimal Credit, string? Memo);
    private sealed record JournalRequest(string Number, string Description, DateTime EntryDateUtc, List<JournalLineRequest> Lines);
    private sealed record PlanRequest(int InstallmentCount, DateTime FirstDueAtUtc);
    private sealed record InstallmentPaymentRequest(decimal Amount, string Method);
    private sealed record AccountRow(Guid Id, string Code, string Name, string TypeText, bool IsActive);
    private sealed record CashboxRow(Guid Id, string Name, string CurrencyCode, decimal Balance);
    private sealed record JournalRow(Guid Id, string Number, string Description, decimal DebitTotal, decimal CreditTotal, string StatusText, DateTime EntryDateUtc);
    private sealed record PlanRow(Guid Id, Guid InvoiceId, decimal TotalAmount, decimal PaidAmount, decimal Balance, string StatusText);
}
