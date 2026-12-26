using System.Globalization;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Domain.Invoicing;

public static class InvoiceCalculator
{
    public const string SupportedCurrency = "VND";

    public static InvoiceCalculation Calculate(InvoiceCalculationInput input)
    {
        var lease = input.Lease;
        var month = input.BillingMonth;

        var errors = new List<InvoiceIssue>();
        var warnings = new List<InvoiceIssue>();
        var lines = new List<InvoiceLine>();

        var currency = input.Settings?.Currency ?? SupportedCurrency;
        if (!string.Equals(currency, SupportedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new(InvoiceIssueCode.UnsupportedCurrency,
                $"Only {SupportedCurrency} invoices are supported (organization currency: {currency})"));
        }

        if (lease.Status == LeaseStatus.Draft)
        {
            errors.Add(new(InvoiceIssueCode.LeaseNotBillable, "A draft lease cannot be invoiced"));
        }

        if (input.HasInvoiceForMonth)
        {
            errors.Add(new(InvoiceIssueCode.AlreadyInvoiced, $"The lease already has an invoice for {month}"));
        }

        var lastDayOfStay = lease.LastDayOfStay;
        var startMonth = BillingMonth.Of(lease.StartDate);
        BillingMonth? endMonth = lastDayOfStay is { } lastDay ? BillingMonth.Of(lastDay) : null;

        if (month < startMonth)
        {
            errors.Add(new(InvoiceIssueCode.MonthBeforeStart,
                $"The lease starts on {lease.StartDate:yyyy-MM-dd}, after {month}"));
        }
        else if (endMonth is { } lastMonth && month > lastMonth.AddMonths(1))
        {
            errors.Add(new(InvoiceIssueCode.MonthAfterEnd,
                $"The lease ended on {lastDayOfStay:yyyy-MM-dd}; it can be invoiced up to {lastMonth.AddMonths(1)}"));
        }

        // Null when the lease does not occupy the room in this month (before it starts, the month after it ends, or never)
        var stay = month < startMonth || month > endMonth || lease.EndedBeforeStart
            ? null
            : BillablePeriod.Of(month, lease.StartDate, lastDayOfStay);

        var billableServices = input.LeaseServices.Where(s => s.IsBillable(input.Services[s.ServiceId])).ToList();

        if (stay is not null)
        {
            lines.Add(new(
                $"Rent {Month(month)}{stay.Suffix}",
                1,
                lease.MonthlyRent,
                stay.Prorate(lease.MonthlyRent),
                InvoiceItemSourceType.Rent,
                lease.Id));

            // Once the lease has ended the deposit would only be collected to be returned. A renewal keeps the deposit of
            // the lease it renews, but bills its own when that lease closed before it was ever invoiced
            if (lease.Status == LeaseStatus.Active && lease.DepositAmount > 0 && input.DepositBilledInChain == 0)
            {
                lines.Add(new(
                    "Deposit", 1, lease.DepositAmount, lease.DepositAmount, InvoiceItemSourceType.Deposit, lease.Id));
            }
        }

        AddMeteredLines(input, lines, warnings);

        if (stay is not null && lease.Status == LeaseStatus.Active && month > startMonth)
        {
            CheckMonthReadings(input, billableServices, errors, warnings);
        }

        if (stay is not null)
        {
            AddRecurringLines(input, billableServices, stay, lines);
        }

        lines.AddRange(input.CustomLines);

        if (lines.Count == 0)
        {
            errors.Add(new(InvoiceIssueCode.NoItems, $"There is nothing to invoice for {month}"));
        }

        var vatRate = input.Settings?.VatRate ?? 0;
        var totals = InvoiceTotals.Compute(
            lines.Select(l => (l.SourceType, l.Amount)), vatRate, lateFeeAmount: 0, input.DiscountAmount);

        if (totals.TotalAmount < 0)
        {
            errors.Add(new(InvoiceIssueCode.NegativeTotal, "The invoice total must not be negative"));
        }

        return new InvoiceCalculation
        {
            BillingMonth = month,
            DueDate = ResolveDueDate(lease, input.Property, input.Settings, month, input.Today),
            VatRate = vatRate,
            DiscountAmount = input.DiscountAmount,
            Lines = lines,
            Totals = totals,
            Errors = errors,
            Warnings = warnings
        };
    }

    public static int ResolveBillingDay(Lease lease, Property property, OrganizationSettings? settings) =>
        ResolveBillingDay(lease.BillingDay, property.DefaultBillingDay, settings?.DefaultBillingDay, lease.StartDate);

    public static int ResolveBillingDay(
        int? leaseBillingDay, int? propertyBillingDay, int? organizationBillingDay, DateOnly leaseStartDate) =>
        leaseBillingDay ?? propertyBillingDay ?? organizationBillingDay ?? leaseStartDate.Day;

    // Day 29–31 falls on the last day of shorter months
    public static DateOnly BillingDateOf(BillingMonth month, int billingDay) =>
        month.FirstDay.AddDays(Math.Min(billingDay, month.LastDay.Day) - 1);

    public static DateOnly ResolveDueDate(
        Lease lease, Property property, OrganizationSettings? settings, BillingMonth month, DateOnly today)
    {
        var billingDate = BillingDateOf(month, ResolveBillingDay(lease, property, settings));
        var graceDays = property.LateFee.GraceDays ?? settings?.LateFee.GraceDays ?? 0;

        return (billingDate > today ? billingDate : today).AddDays(graceDays);
    }

    public static LateFeePolicy ResolveLateFee(Property? property, OrganizationSettings? settings) =>
        property?.LateFee.Type is not null ? property.LateFee : settings?.LateFee ?? LateFeePolicy.None;

    private static void AddMeteredLines(
        InvoiceCalculationInput input, List<InvoiceLine> lines, List<InvoiceIssue> warnings)
    {
        var activeLeaseServices = input.LeaseServices.Where(s => s.IsActive).ToDictionary(s => s.ServiceId);

        foreach (var reading in input.UninvoicedReadings
            .OrderBy(r => input.Services[r.ServiceId].Name)
            .ThenBy(r => r.ReadOn)
            .ThenBy(r => r.CreatedAt))
        {
            var service = input.Services[reading.ServiceId];

            if (!activeLeaseServices.TryGetValue(reading.ServiceId, out var leaseService))
            {
                warnings.Add(new(InvoiceIssueCode.ServiceNotOnLease,
                    $"The {service.Name} reading of {Describe(reading)} is not billed: the lease does not pay for {service.Name}",
                    service.Id));
                continue;
            }

            if (reading.PreviousValue is not { } previous)
            {
                warnings.Add(new(InvoiceIssueCode.ReadingWithoutConsumption,
                    $"The first {service.Name} reading ({Describe(reading)}) has no previous value and is not billed",
                    service.Id));
                continue;
            }

            var consumption = reading.CurrentValue - previous;
            var unitPrice = leaseService.EffectiveUnitPrice(service);
            var period = reading.ReadingMonth is not { } readingMonth ? $" (move-out {Day(reading.ReadOn)})"
                : readingMonth == input.BillingMonth ? ""
                : $" (period {Month(readingMonth)})";

            lines.Add(new(
                $"{service.Name}: {Number(previous)} → {Number(reading.CurrentValue)} ({Number(consumption)} {service.Unit}){period}",
                consumption,
                unitPrice,
                Money.Round(consumption * unitPrice),
                InvoiceItemSourceType.Utility,
                reading.Id));
        }
    }

    private static void CheckMonthReadings(
        InvoiceCalculationInput input,
        IEnumerable<LeaseUtilityService> billableServices,
        List<InvoiceIssue> errors,
        List<InvoiceIssue> warnings)
    {
        var month = input.BillingMonth;

        foreach (var leaseService in billableServices
            .Where(s => input.Services[s.ServiceId].BillingMethod == UtilityBillingMethod.Metered)
            .OrderBy(s => input.Services[s.ServiceId].Name))
        {
            var service = input.Services[leaseService.ServiceId];
            var reading = input.MonthReadings.FirstOrDefault(r => r.ServiceId == service.Id);

            if (reading is null)
            {
                errors.Add(new(InvoiceIssueCode.MissingReading,
                    $"No {service.Name} reading has been recorded for {month}", service.Id));
            }
            else if (reading.BilledLeaseId != input.Lease.Id)
            {
                warnings.Add(new(InvoiceIssueCode.ReadingBilledElsewhere,
                    $"The {service.Name} reading of {month} is billed to another lease or to nobody", service.Id));
            }
        }
    }

    private static void AddRecurringLines(
        InvoiceCalculationInput input,
        IEnumerable<LeaseUtilityService> billableServices,
        BillablePeriod stay,
        List<InvoiceLine> lines)
    {
        var month = Month(input.BillingMonth);
        var tenantCount = input.Lease.CountTenantsIn(input.BillingMonth);

        foreach (var leaseService in billableServices
            .Where(s => input.Services[s.ServiceId].BillingMethod != UtilityBillingMethod.Metered)
            .OrderBy(s => input.Services[s.ServiceId].Name))
        {
            var service = input.Services[leaseService.ServiceId];
            var quantity = leaseService.BillableQuantity(service, tenantCount);

            if (quantity == 0)
            {
                continue;
            }

            var detail = service.BillingMethod == UtilityBillingMethod.PerTenant
                ? $" ({quantity} tenant{(quantity == 1 ? "" : "s")})"
                : quantity > 1 ? $" (x{quantity})" : "";

            lines.Add(new(
                $"{service.Name} {month}{detail}{stay.Suffix}",
                quantity,
                leaseService.EffectiveUnitPrice(service),
                stay.Prorate(leaseService.ChargeFor(service, tenantCount)),
                InvoiceItemSourceType.Utility,
                service.Id));
        }
    }

    private static string Month(BillingMonth month) => month.FirstDay.ToString("MM/yyyy", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString("#,0.##", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    // Only periodic and move-out readings are billed to a lease (a move-in reading bills nobody)
    private static string Describe(UtilityReading reading) =>
        reading.ReadingMonth is { } month ? month.ToString() : $"move-out {Day(reading.ReadOn)}";
}
