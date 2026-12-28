using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Invoicing;

// The lease of every test starts on 16/06/2026 and is billed from the 16th to the 15th
public class InvoicePeriodTests
{
    private static readonly DateOnly Start = new(2026, 6, 16);
    private static readonly BillingMonth June = BillingMonth.Of(Start);
    private static readonly BillingMonth July = June.AddMonths(1);

    private readonly Room _room = TestRooms.New();
    private readonly UtilityService _electricity;
    private readonly UtilityService _internet;
    private readonly UtilityService _garbage;
    private readonly List<UtilityReading> _readings = [];

    public InvoicePeriodTests()
    {
        _electricity = Service("Electricity", UtilityBillingMethod.Metered, 3_500);
        _internet = Service("Internet", UtilityBillingMethod.Fixed, 100_000);
        _garbage = Service("Garbage", UtilityBillingMethod.PerTenant, 20_000);
    }

    private UtilityService Service(string name, UtilityBillingMethod method, decimal price) =>
        TestEntities.New<UtilityService>(new
        {
            PropertyId = _room.PropertyId,
            Name = name,
            Type = UtilityType.Other,
            BillingMethod = method,
            Unit = method == UtilityBillingMethod.Metered ? "kWh" : "month",
            DefaultUnitPrice = price,
            IsActive = true,
            CreatedBy = SentinelActors.System
        });

    private Lease NewLease(DateOnly? endDate = null, decimal depositAmount = 0, params TestLeases.TenantSpec[] tenants) =>
        TestLeases.Active(
            Start,
            endDate,
            depositAmount: depositAmount,
            room: _room,
            utilityServices: [new(_electricity, null, 1), new(_internet, null, 1), new(_garbage, null, 1)],
            tenants: tenants);

    private void Read(Lease lease, BillingMonth month, DateOnly readOn, decimal previous, decimal current) =>
        _readings.Add(TestEntities.New<UtilityReading>(new
        {
            RoomId = lease.RoomId,
            ServiceId = _electricity.Id,
            Service = _electricity,
            ReadOn = readOn,
            ReadingMonth = month,
            BilledLeaseId = lease.Id,
            PreviousValue = previous,
            CurrentValue = current,
            CreatedBy = SentinelActors.System
        }));

    private InvoiceCalculation Calculate(Lease lease, BillingMonth month, DateOnly today, decimal depositBilledInChain = 0) =>
        InvoiceCalculator.Calculate(new InvoiceCalculationInput
        {
            Lease = lease,
            Property = Property.Create(
                Guid.NewGuid(),
                new PropertyDetails("Property", null, null, null, null, null, IsActive: true, DefaultBillingDay: null, LateFeePolicy.None),
                SentinelActors.System),
            Settings = null,
            BillingMonth = month,
            Today = today,
            LeaseServices = lease.UtilityServices.ToList(),
            Services = lease.UtilityServices.Select(s => s.Service!).ToDictionary(s => s.Id),
            UninvoicedReadings = _readings,
            MonthReadings = _readings.Where(r => r.ReadingMonth == month).ToList(),
            DepositBilledInChain = depositBilledInChain,
            HasInvoiceForMonth = false
        });

    private static IEnumerable<(string, decimal)> Lines(InvoiceCalculation calculation) =>
        calculation.Lines.Select(l => (l.Description, l.Amount));

    [Fact]
    public void FirstPeriod_BillsAWholeMonthInAdvanceAndTheDepositWithoutAReading()
    {
        var calculation = Calculate(NewLease(depositAmount: 6_000_000), June, today: Start);

        Assert.True(calculation.CanCreate);
        Assert.Equal(
            [
                ("Rent 16/06/2026 - 15/07/2026", 3_000_000m),
                ("Deposit", 6_000_000m),
                ("Garbage 16/06/2026 - 15/07/2026 (1 tenant)", 20_000m),
                ("Internet 16/06/2026 - 15/07/2026", 100_000m)
            ],
            Lines(calculation));
        Assert.Equal(Start, calculation.DueDate);
    }

    [Fact]
    public void SecondPeriod_BillsTheNextMonthInAdvanceAndTheElectricityUsedSoFar()
    {
        var lease = NewLease();
        Read(lease, July, readOn: new DateOnly(2026, 7, 15), previous: 100, current: 200);

        var calculation = Calculate(lease, July, today: new DateOnly(2026, 7, 15));

        Assert.True(calculation.CanCreate);
        Assert.Equal(
            [
                ("Rent 16/07/2026 - 15/08/2026", 3_000_000m),
                ("Electricity: 100 → 200 (100 kWh)", 350_000m),
                ("Garbage 16/07/2026 - 15/08/2026 (1 tenant)", 20_000m),
                ("Internet 16/07/2026 - 15/08/2026", 100_000m)
            ],
            Lines(calculation));
        Assert.Equal(new DateOnly(2026, 7, 16), calculation.DueDate);
    }

    [Fact]
    public void SecondPeriod_WithoutAReading_CannotBeCreated()
    {
        var calculation = Calculate(NewLease(), July, today: new DateOnly(2026, 7, 16));

        Assert.Equal(InvoiceIssueCode.MissingReading, Assert.Single(calculation.Errors).Code);
    }

    [Theory]
    [InlineData("2026-07-17")] // two days
    [InlineData("2026-07-25")]
    [InlineData("2026-08-15")]
    public void LastPeriod_HoweverShortTheStay_IsBilledAsAWholeMonth(string endDate)
    {
        var lease = NewLease(endDate: DateOnly.Parse(endDate));
        Read(lease, July, readOn: new DateOnly(2026, 7, 15), previous: 100, current: 200);

        Assert.Equal(
            [
                ("Rent 16/07/2026 - 15/08/2026", 3_000_000m),
                ("Electricity: 100 → 200 (100 kWh)", 350_000m),
                ("Garbage 16/07/2026 - 15/08/2026 (1 tenant)", 20_000m),
                ("Internet 16/07/2026 - 15/08/2026", 100_000m)
            ],
            Lines(Calculate(lease, July, today: new DateOnly(2026, 7, 16))));
    }

    [Fact]
    public void FirstPeriod_TerminatedOnTheMoveInDay_IsBilledAsAWholeMonth()
    {
        var lease = NewLease();
        lease.Terminate(
            new DateTimeOffset(Start.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero), Start, SentinelActors.System, Start, "reason");

        Assert.Equal(("Rent 16/06/2026 - 15/07/2026", 3_000_000m), Lines(Calculate(lease, June, today: Start)).First());
    }

    // Ends on 10/07, inside the June period: July has readings to bill but no rent
    [Fact]
    public void MonthOfTheEndDate_AfterTheLastPeriod_BillsOnlyTheReadings()
    {
        var lease = NewLease(endDate: new DateOnly(2026, 7, 10));
        Read(lease, July, readOn: new DateOnly(2026, 7, 10), previous: 100, current: 180);

        var calculation = Calculate(lease, July, today: new DateOnly(2026, 7, 11));

        Assert.True(calculation.CanCreate);
        Assert.Equal([("Electricity: 100 → 180 (80 kWh)", 280_000m)], Lines(calculation));
    }

    [Theory]
    [InlineData("2026-07-15", 2)]
    [InlineData("2026-07-16", 1)]
    public void PerTenantService_CountsTheTenantsOfThePeriod(string joinedDate, int expectedTenants)
    {
        var lease = NewLease(tenants: [new(), new(DateOnly.Parse(joinedDate))]);

        var garbage = Calculate(lease, June, today: Start).Lines.Single(l => l.SourceId == _garbage.Id);

        Assert.Equal(expectedTenants, garbage.Quantity);
    }
}
