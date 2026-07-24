using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Domain.Entities;

/// <summary>
/// A symbol this platform tracks. Adding a new symbol is a data change (insert a row
/// here plus its LotSizes/ExpiryConventions rows), never a code change (§11).
/// </summary>
public sealed class Symbol
{
    public long SymbolId { get; set; }
    public required string Code { get; set; }          // 'NIFTY', 'BANKNIFTY', 'WIPRO', ...
    public required SymbolType SymbolType { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// One trading holiday for one exchange segment, ingested from
/// GET /api/holiday-master?type=trading (§3.4). This platform uses the FO segment key,
/// which is not always identical to the CM (equities) segment — special sessions such as
/// Muhurat Trading can differ by segment.
/// </summary>
public sealed class TradingHoliday
{
    public long HolidayId { get; set; }
    public required DateOnly HolidayDate { get; set; }
    public required string Segment { get; set; }        // 'FO', 'CM', 'CD', 'COM', ...
    public required string Description { get; set; }
}
