using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Media;

namespace BoardingHouse.Domain.Properties;

public class RoomAsset : BaseEntity, IAggregateRoot
{
    public Guid RoomId { get; private set; }
    public Room? Room { get; private set; }

    public string Name { get; private set; } = null!;
    public int Quantity { get; private set; } = 1;
    public DateOnly? PurchaseDate { get; private set; }
    public decimal? PurchaseUnitPrice { get; private set; }
    public AssetCondition Condition { get; private set; } = AssetCondition.Good;
    public string? Note { get; private set; }

    // Set when this row was split off another asset (e.g. 1 of 4 chairs damaged): the row it came from
    public Guid? SplitFromAssetId { get; private set; }

    private readonly List<RoomAssetConditionHistory> _conditionHistories = [];

    // Recording an entry only appends, so it works on an asset loaded without them; editing or removing needs them loaded
    public IReadOnlyCollection<RoomAssetConditionHistory> ConditionHistories => _conditionHistories;

    private RoomAsset() { }

    public static RoomAsset Create(
        Guid id,
        Guid roomId,
        string name,
        int quantity,
        DateOnly? purchaseDate,
        decimal? purchaseUnitPrice,
        string? note,
        IReadOnlyList<MediaAsset> photos,
        Guid createdBy,
        DateTimeOffset now)
    {
        EnsureValid(name, quantity, purchaseUnitPrice);

        var asset = new RoomAsset
        {
            Id = id,
            RoomId = roomId,
            Name = name,
            Quantity = quantity,
            PurchaseDate = purchaseDate,
            PurchaseUnitPrice = purchaseUnitPrice,
            Condition = AssetCondition.Good,
            Note = note,
            CreatedBy = createdBy
        };

        asset._conditionHistories.Add(new RoomAssetConditionHistory(
            asset.Id, oldCondition: null, asset.Condition, note: null, photos, createdBy, now));

        return asset;
    }

    public void Update(string name, int quantity, DateOnly? purchaseDate, decimal? purchaseUnitPrice, string? note)
    {
        EnsureValid(name, quantity, purchaseUnitPrice);

        Name = name;
        Quantity = quantity;
        PurchaseDate = purchaseDate;
        PurchaseUnitPrice = purchaseUnitPrice;
        Note = note;
    }

    public RoomAssetConditionHistory ChangeCondition(
        AssetCondition newCondition,
        string? note,
        IReadOnlyList<MediaAsset> photos,
        Guid changedBy,
        DateTimeOffset now)
    {
        var history = new RoomAssetConditionHistory(Id, Condition, newCondition, note, photos, changedBy, now);
        _conditionHistories.Add(history);
        Condition = newCondition;

        return history;
    }

    public void EnsureCanUpdateConditionHistory(Guid historyId, IReadOnlyCollection<Guid> removeMediaIds, int addedCount) =>
        GetLatestConditionHistory(historyId).EnsureCanUpdatePhotos(removeMediaIds, addedCount);

    public (RoomAssetConditionHistory History, IReadOnlyList<MediaAsset> RemovedPhotos) UpdateConditionHistory(
        Guid historyId,
        Change<string?> note,
        IReadOnlyCollection<Guid> removeMediaIds,
        IReadOnlyList<MediaAsset> addedPhotos,
        Guid actor,
        DateTimeOffset now)
    {
        var history = GetLatestConditionHistory(historyId);
        return (history, history.Update(note, removeMediaIds, addedPhotos, actor, now));
    }

    // When the asset is deleted: gives back every photo so the caller can remove the files.
    public IReadOnlyList<MediaAsset> RemoveAllConditionPhotos() =>
        _conditionHistories.SelectMany(h => h.RemoveAllPhotos()).ToList();

    public RoomAsset Split(
        int quantity,
        AssetCondition newCondition,
        string? note,
        Guid changedBy,
        DateTimeOffset now)
    {
        EnsureQuantityValid(quantity);

        if (quantity >= Quantity)
        {
            throw new DomainException(
                $"Quantity must be less than the asset's quantity ({Quantity}); to change the condition of the whole row, record a condition history entry instead");
        }

        var split = new RoomAsset
        {
            RoomId = RoomId,
            Name = Name,
            Quantity = quantity,
            PurchaseDate = PurchaseDate,
            PurchaseUnitPrice = PurchaseUnitPrice,
            Condition = newCondition,
            Note = Note,
            SplitFromAssetId = Id,
            CreatedBy = changedBy
        };

        Quantity -= quantity;

        split._conditionHistories.Add(
            new RoomAssetConditionHistory(split.Id, Condition, newCondition, note, [], changedBy, now));

        return split;
    }

    private RoomAssetConditionHistory GetLatestConditionHistory(Guid historyId)
    {
        var history = _conditionHistories.FirstOrDefault(h => h.Id == historyId)
            ?? throw DomainException.NotFound($"Room asset condition history '{historyId}' not found");

        if (history != _conditionHistories.OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).Last())
        {
            throw DomainException.Conflict(
                "Only the latest condition entry of an asset can be updated; record a new condition entry instead");
        }

        return history;
    }

    private static void EnsureValid(string name, int quantity, decimal? purchaseUnitPrice)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Name is required");
        }

        EnsureQuantityValid(quantity);

        if (purchaseUnitPrice <= 0)
        {
            throw new DomainException("PurchaseUnitPrice must be greater than 0");
        }
    }

    private static void EnsureQuantityValid(int quantity)
    {
        if (quantity < 1)
        {
            throw new DomainException("Quantity must be at least 1");
        }
    }
}
