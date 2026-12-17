# MediCarePharmacy — UI Design Guidelines

This guide defines the shared visual design system, WPF resource keys, reusable components, table standards, and MVVM navigation conventions for all four MediCarePharmacy team members.

> **Core Principle:** MediCarePharmacy is a desktop business management application. Prioritize clarity, high contrast, consistent spacing, crisp `1px` borders, minimal corner rounding (`4px`), and scannable data tables. Avoid decorative gradients, drop shadows, oversized cards, and fabricated placeholder figures.

---

## 1. Color Palette (`Resources/Colors.xaml`)

Always bind colors via `{StaticResource ...}` brushes from `Resources/Colors.xaml` rather than hardcoding hex codes in module views.

| Role | Hex | Resource Brush Key | Usage |
| :--- | :--- | :--- | :--- |
| Primary Teal | `#0F766E` | `PrimaryTealBrush` | Primary action buttons, active sidebar item, focus border |
| Primary Teal Hover | `#115E59` | `PrimaryTealHoverBrush` | Primary button hover state |
| Dark Navy | `#0F172A` | `DarkNavyBrush` | Left navigation sidebar, user initials avatar |
| Main Background | `#F8FAFC` | `MainBackgroundBrush` | Main window workspace backdrop, table headers |
| Surface Background | `#FFFFFF` | `SurfaceBackgroundBrush` | Content panels, forms, inputs, table rows |
| Border | `#E2E8F0` | `BorderBrushDefault` | Panel dividers, card/table borders, header separator |
| Strong Border | `#CBD5E1` | `BorderBrushStrong` | Input borders (`TextBox`, `ComboBox`, `DatePicker`, secondary buttons) |
| Primary Text | `#0F172A` | `PrimaryTextBrush` | Headings, labels, cell values, body text |
| Secondary Text | `#64748B` | `SecondaryTextBrush` | Subtitles, helper hints, metadata, table column headers |
| Success | `#16A34A` | `SuccessBrush` / `SuccessSubtleBrush` / `SuccessTextBrush` | Healthy stock, completed sale, successful DB check |
| Warning | `#D97706` | `WarningBrush` / `WarningSubtleBrush` / `WarningTextBrush` | Low-stock alert, near-expiry warning |
| Error | `#DC2626` | `ErrorBrush` / `ErrorSubtleBrush` / `ErrorTextBrush` | Validation errors, expired batches, destructive confirmation |

---

## 2. Typography (`Resources/Typography.xaml`)

All controls use **`Segoe UI`** (`PrimaryFontFamily`).

| Style Key | Size | Weight | Color | Intended Usage |
| :--- | :--- | :--- | :--- | :--- |
| `PageTitleTextStyle` | `20px` | SemiBold | `#0F172A` | Top header page title |
| `PageSubtitleTextStyle` | `12.5px` | Regular | `#64748B` | Top header subtitle |
| `SectionHeadingTextStyle` | `15px` | SemiBold | `#0F172A` | Panel and dialog headings |
| `BodyTextStyle` | `13px` | Regular | `#0F172A` | Primary body copy |
| `SecondaryTextStyle` | `12.5px` | Regular | `#64748B` | Descriptions and secondary metadata |
| `MetricLabelTextStyle` | `12.5px` | SemiBold | `#64748B` | KPI metric titles |
| `MetricValueTextStyle` | `24px` | Bold | `#0F172A` | KPI metric figures (`LKR` or counts) |
| `FormLabelStyle` | `12.5px` | SemiBold | `#0F172A` | Field labels above form inputs (`Margin="0,0,0,6"`) |
| `FormHintStyle` | `11.5px` | Regular | `#64748B` | Short guidance below form inputs |
| `ValidationMessageStyle` | `12px` | Regular | `#DC2626` | Inline validation errors below fields |

---

## 3. Spacing, Alignment & Corner Radius

- **Grid Unit:** Use multiples of `4px` (`4`, `8`, `12`, `16`, `24`).
- **Outer Workspace Padding:** `24px` (handled automatically by `MainWindow.xaml`).
- **Between Stacked Panels / Sections:** `16px`.
- **Internal Panel Padding (`SurfacePanelStyle`):** `16px`.
- **Button Spacing (Horizontal Toolbars / Dialog Footers):** `8px`.
- **Corner Radius:** Standardize on `4px` everywhere (`Border`, `Button`, `TextBox`, `StatusBadge`).
- **Minimum Control Height:** `34px` for buttons, text inputs, search bars, combo boxes, and date pickers so horizontal toolbars align evenly.
- **Currency Formatting:** Prefix monetary columns and labels with `LKR` and right-align numeric currency values in tables where practical (`StringFormat=N2`).

---

## 4. Reusable Styles & Components

All style dictionaries are merged automatically via `Resources/Styles.xaml` in `App.xaml`.

### 4.1 Form Controls (`Resources/Controls.xaml`)
```xml
<!-- Buttons -->
<Button Content="Save Medicine" Style="{StaticResource PrimaryButtonStyle}" />
<Button Content="Cancel" Style="{StaticResource SecondaryButtonStyle}" />
<Button Content="Deactivate" Style="{StaticResource DangerButtonStyle}" />

<!-- Inputs -->
<TextBlock Text="Generic Name" Style="{StaticResource FormLabelStyle}" />
<TextBox Text="{Binding GenericName, UpdateSourceTrigger=PropertyChanged}"
         Style="{StaticResource StandardTextBoxStyle}" />
<TextBlock Text="{Binding GenericNameError}" Style="{StaticResource ValidationMessageStyle}" />

<!-- Password -->
<PasswordBox Style="{StaticResource StandardPasswordBoxStyle}" />

<!-- Search Input (Tag sets the placeholder text) -->
<TextBox Text="{Binding SearchText, UpdateSourceTrigger=PropertyChanged}"
         Tag="Search by generic name, brand, or barcode..."
         Style="{StaticResource SearchTextBoxStyle}" />

<!-- Selection & Dates -->
<ComboBox ItemsSource="{Binding Categories}" Style="{StaticResource StandardComboBoxStyle}" />
<DatePicker SelectedDate="{Binding ExpiryDate}" Style="{StaticResource StandardDatePickerStyle}" />
```

### 4.2 Reusable UserControls (`Views/Components/`)
Import the namespace: `xmlns:components="clr-namespace:MediCarePharmacy.Views.Components"`

- **Status Indicators (`StatusBadge`):**
  ```xml
  <components:StatusBadge Text="In Stock" Status="Success" />
  <components:StatusBadge Text="Low Stock" Status="Warning" />
  <components:StatusBadge Text="Expired" Status="Error" />
  <components:StatusBadge Text="Inactive" Status="Neutral" />
  ```
- **Empty States (`EmptyStateView`):**
  ```xml
  <components:EmptyStateView Title="No medicines found"
                             Description="Add a new medicine or clear your search filter."
                             ActionText="Add Medicine"
                             ActionCommand="{Binding AddMedicineCommand}" />
  ```
- **Loading Overlay (`LoadingOverlay`):** Place as the last child inside a `Grid` to cover content while `IsBusy` is `true`:
  ```xml
  <components:LoadingOverlay IsLoading="{Binding IsBusy}" Message="Loading inventory..." />
  ```
- **Confirmation Dialog (`IDialogService` / `DialogService`):**
  ```csharp
  bool confirmed = _dialogService.Confirm(
      title: "Deactivate Medicine",
      message: "Deactivating this medicine prevents future purchases and sales while preserving historical invoices.",
      confirmText: "Deactivate",
      isDestructive: true);
  ```

---

## 5. DataGrid Table Design Standards

Always apply `Style="{StaticResource StandardDataGridStyle}"`:
- Horizontal grid lines only (`#E2E8F0`), `38px` minimum row height, `#F8FAFC` column headers, read-only full-row selection.
- Define explicit columns (`AutoGenerateColumns="False"`).
- Always pair tables with an `EmptyStateView` when the item collection has zero rows (never show raw blank grids without explanation).
- Keep primary identifier columns (`Code`, `Invoice No`, `Batch No`) fixed width, description/name columns `*`, and numeric/action columns compact and aligned.

---

## 6. Navigation Architecture & View Registration

Navigation is driven by `INavigationService` (`Services/Navigation/NavigationService.cs`) and typed `DataTemplate` mappings in `Resources/NavigationViewTemplates.xaml`.

To replace a placeholder module or register a new destination:
1. Build your `UserControl` inside your module's `Views/<Module>/` folder and ViewModel (inheriting `BaseViewModel`) inside `ViewModels/<Module>/`.
2. Set `PageTitle` and `PageSubtitle` in your ViewModel constructor — `MainViewModel` automatically updates the top shell header.
3. Update your module's registration line in `Services/Navigation/NavigationBootstrapper.cs` (e.g., pass required Services/Repositories to your ViewModel constructor).
4. Ensure the ViewModel-to-View mapping exists in `Resources/NavigationViewTemplates.xaml`.

---

## 7. Modular Folder Structure

```text
MediCarePharmacy/
├── Data/                 # Shared MySqlConnector configuration & connection layer
├── Database/             # Phase 02 SQL scripts, ERD, Data Dictionary, Business Rules
├── Docs/                 # UI Design Guidelines & Team Development Guide
├── Helpers/              # ObservableObject, RelayCommand, AsyncRelayCommand, converters
├── Models/               # Domain entity models (organized per module as implemented)
├── Repositories/         # Data access classes (Admin, Auth, Inventory, Purchasing, Reports, Sales)
├── Resources/            # Centralized XAML design system (Colors, Typography, Controls, Templates)
├── Services/             # Common (DialogService), Navigation, and per-module business services
├── ViewModels/           # Shell, Diagnostics, Dashboard, and per-module ViewModels
└── Views/                # MainWindow shell, Components, Diagnostics, Dashboard, and per-module Views
```
