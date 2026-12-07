using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Walkabout.Taxes;

namespace MyMoney.App.Reports;

/// <summary>
/// The options of the <see cref="RetirementPlanReport"/>. It has the shape of the WPF report's RetirementPlanState, so
/// the same "RetirementPlanState.xml" file (in the "Reports" folder next to the database) is read and written by both apps.
/// </summary>
[XmlRoot("RetirementPlanState")]
public sealed class RetirementPlanState
{
    /// <summary>The file name the WPF app uses (its state type name plus ".xml").</summary>
    public const string FileName = "RetirementPlanState.xml";

    /// <summary>The date of the plan: always today.</summary>
    public DateTime ReportDate { get; set; } = DateTime.Today;

    /// <summary>The currency the amounts are normalized to, or null for the default currency.</summary>
    public string? NormalizedCurrency { get; set; }

    /// <summary>The average annual rate of return of the investments (0.05 is 5%).</summary>
    public decimal InvestmentRateOfReturn { get; set; } = 0.05M;

    /// <summary>The average annual inflation applied to the desired income (0.04 is 4%).</summary>
    public decimal InflationRate { get; set; } = 0.04M;

    /// <summary>The income wanted in the first year of retirement, in today's money.</summary>
    public decimal DesiredAnnualIncome { get; set; } = 200000;

    /// <summary>Your age now.</summary>
    public int CurrentAge { get; set; } = 60;

    /// <summary>Your spouse's age now (used when filing as married).</summary>
    public int SpouseAge { get; set; } = 60;

    /// <summary>The federal (and state) tax filing status.</summary>
    public TaxFilingStatus TaxFilingStatus { get; set; } = TaxFilingStatus.Single;

    /// <summary>The state taxes are filed in: its name or abbreviation.</summary>
    public string TaxFilingState { get; set; } = "WA";

    /// <summary>The age income starts being drawn from the investments.</summary>
    public int RetirementAge { get; set; } = 65;

    /// <summary>The last age simulated.</summary>
    public int GraduationAge { get; set; } = 95;

    /// <summary>What to do with tax-deferred accounts: <see cref="RetirementPlanReport.TaxDeferredStrategyNone"/> or <see cref="RetirementPlanReport.TaxDeferredStrategyRoth"/>.</summary>
    public string TaxDeferredStrategy { get; set; } = RetirementPlanReport.TaxDeferredStrategyNone;

    /// <summary>Over how many years the tax-deferred strategy (a Roth conversion) is spread.</summary>
    public int TaxDeferredStrategyYears { get; set; } = 5;

    /// <summary>The age the tax-deferred strategy starts.</summary>
    public int TaxDeferredStrategyAge { get; set; } = 65;

    /// <summary>The monthly social security payment, when it starts.</summary>
    public decimal SocialSecurityAmount { get; set; } = 3000;

    /// <summary>The age social security starts.</summary>
    public int SocialSecurityAge { get; set; } = 67;

    /// <summary>The spouse's age when their social security starts.</summary>
    public int SocialSecuritySpouseAge { get; set; } = 67;

    /// <summary>The spouse's own monthly social security payment, or 0 for the spousal benefit.</summary>
    public decimal SocialSecuritySpouseAmount { get; set; }

    /// <summary>The average social security cost of living adjustment (0.025 is 2.5%).</summary>
    public decimal SocialSecurityCola { get; set; } = 0.025M;

    /// <summary>How much the IRS raises the tax brackets each year (0.03 is 3%).</summary>
    public decimal TaxBracketInflationRate { get; set; } = 0.03M;

    /// <summary>The social security amounts entered for ages 62, 67 and 70, so switching ages brings back each one.</summary>
    [XmlArrayItem("SocialSecurityAmount")]
    public List<SocialSecurityAmountAtAge>? SocialSecurityAmounts { get; set; }

    /// <summary>Whether the charts stack their series.</summary>
    public bool Stacked { get; set; } = true;

    /// <summary>A copy (the social security amounts list included).</summary>
    public RetirementPlanState Copy()
    {
        RetirementPlanState copy = (RetirementPlanState)this.MemberwiseClone();
        copy.SocialSecurityAmounts = this.SocialSecurityAmounts?.ConvertAll(a => new SocialSecurityAmountAtAge { Age = a.Age, Amount = a.Amount });
        return copy;
    }

    /// <summary>The social security amount recorded for <paramref name="age"/>, or 0.</summary>
    public decimal FindSocialSecurityAmount(int age)
    {
        if (this.SocialSecurityAmounts != null)
        {
            foreach (SocialSecurityAmountAtAge item in this.SocialSecurityAmounts)
            {
                if (item.Age == age)
                {
                    return item.Amount;
                }
            }
        }
        return 0;
    }

    /// <summary>Records <paramref name="amount"/> for <paramref name="age"/> (only the usual ages 62, 67 and 70 are kept).</summary>
    public void SaveSocialSecurityAmount(int age, decimal amount)
    {
        if (age != 62 && age != 67 && age != 70)
        {
            return;
        }
        this.SocialSecurityAmounts ??= [];
        foreach (SocialSecurityAmountAtAge item in this.SocialSecurityAmounts)
        {
            if (item.Age == age)
            {
                item.Amount = amount;
                return;
            }
        }
        this.SocialSecurityAmounts.Add(new SocialSecurityAmountAtAge { Age = age, Amount = amount });
    }

    /// <summary>
    /// Reads the state saved in <paramref name="folder"/> (the WPF app's report folder), or returns the defaults when
    /// there is none or it cannot be read.
    /// </summary>
    public static RetirementPlanState Load(string? folder)
    {
        if (!string.IsNullOrEmpty(folder))
        {
            string path = Path.Combine(folder, FileName);
            try
            {
                if (File.Exists(path))
                {
                    using FileStream stream = File.OpenRead(path);
                    if (new XmlSerializer(typeof(RetirementPlanState)).Deserialize(stream) is RetirementPlanState state)
                    {
                        return state;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                // a damaged or locked file: start from the defaults, as the WPF app does
            }
        }
        return new RetirementPlanState();
    }

    /// <summary>Writes the state to <paramref name="folder"/> (creating it), ignoring failures as the WPF app does.</summary>
    public void Save(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using FileStream stream = File.Create(Path.Combine(folder, FileName));
            new XmlSerializer(typeof(RetirementPlanState)).Serialize(stream, this);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // options not saved: the report itself is fine
        }
    }
}

/// <summary>A social security amount recorded for an age.</summary>
public sealed class SocialSecurityAmountAtAge
{
    /// <summary>The age social security starts.</summary>
    public int Age { get; set; }

    /// <summary>The monthly amount at that age.</summary>
    public decimal Amount { get; set; }
}
