using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The retirement plan, ported from the WPF RetirementPlanReport: a year by year simulation of the investments from the
/// current age to the "graduation" age, drawing the desired income (adjusted for inflation) from dividends, required
/// minimum distributions, social security (with spousal benefits and COLA) and taxable, tax-deferred and tax-free assets,
/// paying federal and state income and capital gains taxes on it. It shows the assets left and the taxes paid, then bar
/// charts of the net worth, the income and the taxes at each age, and of the outcome of a Roth conversion spread over 0
/// to 15 years. The options (the WPF retirement panel) are in <see cref="CreateOptions"/>.
/// </summary>
public sealed class RetirementPlanReport : Report
{
    /// <summary>The tax-deferred strategy that leaves tax-deferred accounts alone.</summary>
    public const string TaxDeferredStrategyNone = "None";

    /// <summary>The tax-deferred strategy that converts tax-deferred accounts to Roth over some years.</summary>
    public const string TaxDeferredStrategyRoth = "Roth Conversion";

    private const double ChartWidth = 1280;
    private const double ChartHeight = 400;

    private static StateTaxes? stateTaxes;

    private readonly StockQuoteCache? cache;
    private readonly List<BarChart> charts = [];
    private Task<RetirementSimulation>? simulation;
    private bool updatingOptions;

    /// <summary>
    /// Creates the plan for <paramref name="money"/> with <paramref name="state"/>'s options (the WPF defaults when
    /// null); <paramref name="cache"/> prices the holdings.
    /// </summary>
    public RetirementPlanReport(MoneyData money, StockQuoteCache? cache, RetirementPlanState? state = null)
        : base(money)
    {
        this.cache = cache;
        this.State = state ?? new RetirementPlanState();
        this.ReportDate = DateTime.Today;
    }

    /// <summary>The options. Changing them directly takes effect at the next generation that resimulates (see <see cref="Invalidate"/>).</summary>
    public RetirementPlanState State { get; }

    /// <summary>The folder the options are saved to after each generation (the WPF "Reports" folder next to the database), or null.</summary>
    public string? StateFolder { get; init; }

    /// <summary>The charts of the last generation: net worth, income, taxes and Roth simulation.</summary>
    public IReadOnlyList<BarChart> Charts => this.charts;

    /// <summary>The assets left at the graduation age, as of the last generation.</summary>
    public decimal TotalAssets { get; private set; }

    /// <summary>The taxes paid during retirement, as of the last generation.</summary>
    public decimal TotalTaxes { get; private set; }

    /// <summary>The names of the states taxes can be filed in.</summary>
    public static IReadOnlyList<string> StateNames => LoadStateTaxes().Data.Select(s => s.Name).ToList();

    /// <summary>Forgets the last simulation, so the next generation runs it again with the current <see cref="State"/>.</summary>
    public void Invalidate() => this.simulation = null;

    /// <inheritdoc />
    public override async Task Generate(ReportWriter writer)
    {
        this.ReportDate = DateTime.Today; // not settable: always today
        this.State.ReportDate = this.ReportDate;
        this.SetDefaultCurrency(writer);

        writer.WriteHeading("Retirement Plan as of " + this.ReportDate.ToString("D"));
        writer.WriteSubHeading("Currency " + this.DefaultCurrency?.Symbol);

        Task<RetirementSimulation> pending = this.simulation ??= this.SimulateAsync(this.State.Copy());
        RetirementSimulation result;
        try
        {
            result = await pending;
        }
        catch
        {
            if (this.simulation == pending)
            {
                this.simulation = null; // try again next time
            }
            throw;
        }

        this.Render(writer, result);
        this.WriteTrailer(writer, this.ReportDate);
        if (!string.IsNullOrEmpty(this.StateFolder))
        {
            this.State.Save(this.StateFolder);
        }
    }

    /// <summary>The WPF retirement panel's fields, wrapped in a few rows; each change runs the simulation again.</summary>
    public override Control? CreateOptions()
    {
        bool hasTaxDeferredAccounts = this.Money.Accounts.GetAccounts(true).Any(a => a.IsTaxDeferred);
        WrapPanel panel = new WrapPanel { Name = "RetirementOptions", Orientation = Orientation.Horizontal, MaxWidth = 1150 };
        RetirementPlanState s = this.State;

        Control Add(Control field)
        {
            panel.Children.Add(field);
            return field;
        }

        Add(this.NumberField("CurrentAge", "Current age", s.CurrentAge, 0, 120, 1, "0", "Enter your current age", v => s.CurrentAge = (int)v));
        Control spouseAge = Add(this.NumberField("SpouseAge", "Spouse age", s.SpouseAge, 0, 120, 1, "0", "Enter the age of your spouse", v => s.SpouseAge = (int)v));
        Add(this.NumberField("RetirementAge", "Retirement age", s.RetirementAge, 0, 120, 1, "0", "Enter desired retirement age", v => s.RetirementAge = (int)v));
        Add(this.NumberField("GraduationAge", "Graduation age", s.GraduationAge, 0, 130, 1, "0", "Enter the age you plan to reach", v => s.GraduationAge = (int)v));

        ComboBox status = new ComboBox { Name = "TaxFilingStatus", MinWidth = 150, ItemsSource = Enum.GetValues<TaxFilingStatus>() };
        status.SelectedItem = s.TaxFilingStatus;
        ToolTip.SetTip(status, "Select your tax filing status");
        Add(Field("Filing status", status));

        ComboBox filingState = new ComboBox { Name = "TaxFilingState", MinWidth = 150, ItemsSource = StateNames, MaxDropDownHeight = 400 };
        filingState.SelectedItem = FindState(s.TaxFilingState).Name;
        ToolTip.SetTip(filingState, "Enter your tax filing state");
        filingState.SelectionChanged += (_, _) =>
        {
            if (filingState.SelectedItem is string name && name != s.TaxFilingState)
            {
                s.TaxFilingState = name;
                this.Resimulate();
            }
        };
        Add(Field("Filing state", filingState));

        Add(this.PercentField("InflationRate", "Inflation rate (%)", s.InflationRate, "Enter the estimated average inflation rate to apply to your desired income", v => s.InflationRate = v));
        Add(this.PercentField("TaxBracketInflationRate", "Tax bracket inflation (%)", s.TaxBracketInflationRate, "The IRS adjusts the brackets up every year to adjust for inflation (%)", v => s.TaxBracketInflationRate = v));
        Add(this.PercentField("RateOfReturn", "Rate of return (%)", s.InvestmentRateOfReturn, "Enter the estimated average rate of return on your investments", v => s.InvestmentRateOfReturn = v));
        Add(this.NumberField("DesiredIncome", "Desired income", s.DesiredAnnualIncome, 0, 100000000, 1000, "N0", "Enter your desired income", v => s.DesiredAnnualIncome = v));

        ComboBox strategy = new ComboBox { Name = "TaxDeferredStrategy", MinWidth = 150, ItemsSource = new[] { TaxDeferredStrategyNone, TaxDeferredStrategyRoth } };
        strategy.SelectedItem = s.TaxDeferredStrategy;
        ToolTip.SetTip(strategy, "Enter your strategy for tax deferred accounts");
        Control strategyField = Add(Field("Tax deferred strategy", strategy));
        Control strategyYears = Add(this.NumberField("TaxDeferredStrategyYears", "Strategy years", s.TaxDeferredStrategyYears, 1, 50, 1, "0", "Enter the number of years to implement this strategy", v => s.TaxDeferredStrategyYears = (int)v));
        Control strategyAge = Add(this.NumberField("TaxDeferredStrategyAge", "Strategy start age", s.TaxDeferredStrategyAge, 0, 120, 1, "0", "Enter the age to start this strategy", v => s.TaxDeferredStrategyAge = (int)v));

        Control amountField = this.NumberField("SocialSecurityAmount", "Social security / month", s.SocialSecurityAmount, 0, 100000, 100, "N0", "Enter the amount you expect to get from social security", v =>
        {
            s.SocialSecurityAmount = v;
            s.SaveSocialSecurityAmount(s.SocialSecurityAge, v);
        });
        NumericUpDown amountBox = (NumericUpDown)((StackPanel)amountField).Children[1];
        Add(amountField);
        Add(this.NumberField("SocialSecurityAge", "Social security age", s.SocialSecurityAge, 0, 120, 1, "0", "Enter the age at which you want to start receiving social security", v =>
        {
            s.SocialSecurityAge = (int)v;
            decimal amount = s.FindSocialSecurityAmount(s.SocialSecurityAge);
            if (amount > 0)
            {
                // bring back the amount entered for this age
                s.SocialSecurityAmount = amount;
                amountBox.Value = amount;
            }
            else
            {
                s.SaveSocialSecurityAmount(s.SocialSecurityAge, s.SocialSecurityAmount);
            }
        }));
        Control spouseAmount = Add(this.NumberField("SocialSecuritySpouseAmount", "Spouse social security / month", s.SocialSecuritySpouseAmount, 0, 100000, 100, "N0",
            "Enter the amount your spouse will expect to get from social security (enter zero to enable spousal social security if filing jointly)", v => s.SocialSecuritySpouseAmount = v));
        Control spouseSocialSecurityAge = Add(this.NumberField("SocialSecuritySpouseAge", "Spouse social security age", s.SocialSecuritySpouseAge, 0, 120, 1, "0",
            "Enter the age at which you want your spouse to start receiving social security (enter 67 if your want to maximize spousal social security)", v => s.SocialSecuritySpouseAge = (int)v));
        Add(this.PercentField("SocialSecurityCola", "Social security COLA (%)", s.SocialSecurityCola, "Enter the average social security COLA (cost of living adjustment)", v => s.SocialSecurityCola = v));

        CheckBox stacked = new CheckBox { Name = "StackedBars", Content = "Stacked bar charts", IsChecked = s.Stacked, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 4) };
        stacked.IsCheckedChanged += (_, _) =>
        {
            // only the drawing changes: no need to simulate again
            s.Stacked = stacked.IsChecked == true;
            foreach (BarChart chart in this.charts.Take(3))
            {
                chart.Stacked = s.Stacked;
            }
        };
        Add(stacked);

        void UpdateVisibility()
        {
            bool married = s.TaxFilingStatus == TaxFilingStatus.Married;
            spouseAge.IsVisible = spouseAmount.IsVisible = spouseSocialSecurityAge.IsVisible = married;
            strategyField.IsVisible = hasTaxDeferredAccounts;
            strategyYears.IsVisible = strategyAge.IsVisible = hasTaxDeferredAccounts && s.TaxDeferredStrategy != TaxDeferredStrategyNone;
        }

        status.SelectionChanged += (_, _) =>
        {
            if (status.SelectedItem is TaxFilingStatus value && value != s.TaxFilingStatus)
            {
                s.TaxFilingStatus = value;
                UpdateVisibility();
                this.Resimulate();
            }
        };
        strategy.SelectionChanged += (_, _) =>
        {
            if (strategy.SelectedItem is string value && value != s.TaxDeferredStrategy)
            {
                s.TaxDeferredStrategy = value;
                UpdateVisibility();
                this.Resimulate();
            }
        };
        UpdateVisibility();

        return new Expander
        {
            Name = "RetirementOptionsExpander",
            Header = "Plan options",
            IsExpanded = true,
            Content = panel,
        };
    }

    /// <summary>The filing state named <paramref name="name"/> (a name or an abbreviation), else the first state, as WPF does.</summary>
    internal static StateData FindState(string? name)
    {
        StateData[] states = LoadStateTaxes().Data;
        return states.FirstOrDefault(s => s.Abbreviation == name || s.Name == name) ?? states[0];
    }

    private static StateTaxes LoadStateTaxes() => stateTaxes ??= StateTaxes.Load();

    private static StackPanel Field(string label, Control input)
    {
        StackPanel field = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 4) };
        field.Children.Add(new TextBlock { Text = label, FontSize = 12 });
        field.Children.Add(input);
        return field;
    }

    private static object GenerateToolTip(ChartDataValue value)
    {
        StackPanel tip = new StackPanel { Orientation = Orientation.Vertical };
        string prefix = value.UserData as string ?? string.Empty;
        if (prefix.Length > 0)
        {
            prefix += " ";
        }
        string title = value.Series?.XAxisLabel is { Length: > 0 } axis ? axis : "Item";
        tip.Children.Add(new TextBlock { Text = title + ": " + value.Label, FontWeight = FontWeight.Bold });
        tip.Children.Add(new TextBlock { Text = prefix + "Amount: " + value.Value.ToString("C0", CultureInfo.CurrentCulture) });
        return tip;
    }

    private static void WriteRow(ReportWriter writer, string label, decimal amount)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph(label);
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(amount.ToString("C0", CultureInfo.CurrentCulture));
        writer.EndCell();
        writer.EndRow();
    }

    private Control NumberField(string name, string label, decimal value, decimal minimum, decimal maximum, decimal increment, string format, string tip, Action<decimal> apply)
    {
        NumericUpDown box = new NumericUpDown
        {
            Name = name,
            Value = value,
            Minimum = minimum,
            Maximum = maximum,
            Increment = increment,
            FormatString = format,
            Width = 140,
            HorizontalContentAlignment = HorizontalAlignment.Right,
        };
        ToolTip.SetTip(box, tip);
        box.ValueChanged += (_, e) =>
        {
            if (!this.updatingOptions && e.NewValue is decimal v && v != e.OldValue)
            {
                // the handler may set other fields (the social security amount for an age): those are not a second change
                this.updatingOptions = true;
                try
                {
                    apply(v);
                }
                finally
                {
                    this.updatingOptions = false;
                }
                this.Resimulate();
            }
        };
        return Field(label, box);
    }

    private Control PercentField(string name, string label, decimal rate, string tip, Action<decimal> apply)
        => this.NumberField(name, label, rate * 100, -100, 100, 0.5M, "0.##", tip, v => apply(v / 100));

    private void Resimulate()
    {
        this.Invalidate();
        this.Regenerate();
    }

    private Task<RetirementSimulation> SimulateAsync(RetirementPlanState state)
    {
        StateData stateTaxRates = FindState(state.TaxFilingState);
        // the simulation walks the transactions and runs 17 times: off the UI thread
        return Task.Run(async () =>
        {
            RetirementSimulation simulation = new RetirementSimulation(this.Money, state, this.cache, this.GetNormalizedAmount, stateTaxRates);
            await simulation.Run();
            await simulation.RunRothSimulation();
            return simulation;
        });
    }

    private void SetDefaultCurrency(ReportWriter writer)
    {
        string? code = this.State.NormalizedCurrency;
        if (!string.IsNullOrEmpty(code))
        {
            Currency? currency = this.Money.Currencies.FindCurrency(code);
            if (currency == null)
            {
                writer.WriteParagraph(string.Format(CultureInfo.CurrentCulture, "Currency {0} not found, please add it using View/Currencies", code),
                    FontStyle.Normal, FontWeight.Normal, Brushes.Salmon);
            }
            else
            {
                this.DefaultCurrency = currency;
            }
        }
        else
        {
            this.DefaultCurrency = this.Money.Currencies.DefaultCurrency;
        }
    }

    private void Render(ReportWriter writer, RetirementSimulation simulation)
    {
        RetirementPlanState state = simulation.State;
        this.charts.Clear();
        this.TotalAssets = simulation.TotalAssets;
        this.TotalTaxes = simulation.TotalTaxes;

        // the summary table, then the charts
        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("450", 450, 450);
        writer.WriteColumnDefinition("100", 100, 620);
        writer.EndColumnDefinitions();

        WriteRow(writer, $"Assets remaining at age {state.GraduationAge}", simulation.TotalAssets);
        if (simulation.FinalFunds is RetirementFunds final)
        {
            WriteRow(writer, "    Taxable assets", final.Taxable);
            if (final.TaxDeferred > 0)
            {
                WriteRow(writer, "    Tax deferred assets", final.TaxDeferred);
            }
            if (final.TaxFree > 0)
            {
                WriteRow(writer, "    Tax free assets", final.TaxFree);
            }
        }
        WriteRow(writer, "Total taxes paid during retirement", simulation.TotalTaxes);
        writer.EndTable();

        writer.WriteHeading($"Net worth at age {state.GraduationAge}");
        this.WriteChart(writer, "NetWorthChart", state.Stacked, simulation.TaxableSeries, simulation.TaxFreeSeries, simulation.TaxDeferredSeries);

        writer.WriteHeading("Income - adjusted for inflation");
        this.WriteChart(writer, "IncomeChart", state.Stacked, simulation.GrossIncomeSeries, simulation.DividendIncomeSeries, simulation.TaxableIncomeSeries,
            simulation.TaxFreeIncomeSeries, simulation.TaxDeferredIncomeSeries, simulation.SocialSecurityIncomeSeries);

        writer.WriteHeading("Taxes paid to get this income");
        this.WriteChart(writer, "TaxesChart", state.Stacked, simulation.IncomeTaxSeries, simulation.StateTaxSeries, simulation.CapitalGainsTaxSeries);

        writer.WriteHeading("Roth Simulation with different years");
        this.WriteChart(writer, "RothChart", false, simulation.RothAssetsSeries, simulation.RothTaxSeries); // no point stacking this one
    }

    private void WriteChart(ReportWriter writer, string name, bool stacked, params ChartDataSeries[] series)
    {
        ChartData data = new ChartData();
        foreach (ChartDataSeries s in series)
        {
            data.AddSeries(s);
        }
        BarChart chart = new BarChart
        {
            Name = name,
            Width = ChartWidth,
            Height = ChartHeight,
            Padding = new Thickness(20, 10, 100, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Stacked = stacked,
            ShowLegend = true,
            Data = data,
            ToolTipGenerator = GenerateToolTip,
        };
        this.charts.Add(chart);
        writer.WriteElement(chart);
    }
}
