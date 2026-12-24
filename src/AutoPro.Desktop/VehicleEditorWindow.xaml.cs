using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AutoPro.Desktop;

public partial class VehicleEditorWindow : Window
{
    public VehicleDraft? Draft { get; private set; }

    public VehicleEditorWindow(VehicleDraft? initial = null)
    {
        InitializeComponent();
        if (initial is null) return;

        Title = "تعديل بيانات السيارة";
        MakeTextBox.Text = initial.Make;
        ModelTextBox.Text = initial.Model;
        YearTextBox.Text = initial.ModelYear.ToString(CultureInfo.InvariantCulture);
        ConditionComboBox.SelectedIndex = initial.Condition == 1 ? 1 : 0;
        VinTextBox.Text = initial.Vin ?? string.Empty;
        PlateTextBox.Text = initial.PlateNumber ?? string.Empty;
        ColorTextBox.Text = initial.Color ?? string.Empty;
        MileageTextBox.Text = initial.MileageKm.ToString(CultureInfo.InvariantCulture);
        PurchasePriceTextBox.Text = initial.PurchasePrice.ToString(CultureInfo.InvariantCulture);
        AskingPriceTextBox.Text = initial.AskingPrice.ToString(CultureInfo.InvariantCulture);
        NotesTextBox.Text = initial.Notes ?? string.Empty;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(YearTextBox.Text.Trim(), out var year) ||
            !int.TryParse(MileageTextBox.Text.Trim(), out var mileage) ||
            !TryParseMoney(PurchasePriceTextBox.Text, out var purchasePrice) ||
            !TryParseMoney(AskingPriceTextBox.Text, out var askingPrice))
        {
            ValidationText.Text = "تحقق من سنة الصنع والمسافة والأسعار؛ يجب إدخال أرقام صحيحة.";
            return;
        }

        var conditionItem = ConditionComboBox.SelectedItem as ComboBoxItem;
        if (conditionItem?.Tag is not string conditionText ||
            !int.TryParse(conditionText, out var condition))
        {
            ValidationText.Text = "اختر حالة السيارة.";
            return;
        }

        if (string.IsNullOrWhiteSpace(MakeTextBox.Text) || string.IsNullOrWhiteSpace(ModelTextBox.Text))
        {
            ValidationText.Text = "الشركة المصنعة والموديل حقول مطلوبة.";
            return;
        }

        Draft = new VehicleDraft(
            MakeTextBox.Text.Trim(),
            ModelTextBox.Text.Trim(),
            year,
            condition,
            purchasePrice,
            askingPrice,
            NullIfEmpty(VinTextBox.Text),
            NullIfEmpty(PlateTextBox.Text),
            NullIfEmpty(ColorTextBox.Text),
            mileage,
            NullIfEmpty(NotesTextBox.Text));

        DialogResult = true;
    }

    private static bool TryParseMoney(string value, out decimal amount) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed record VehicleDraft(
    string Make,
    string Model,
    int ModelYear,
    int Condition,
    decimal PurchasePrice,
    decimal AskingPrice,
    string? Vin,
    string? PlateNumber,
    string? Color,
    int MileageKm,
    string? Notes);
