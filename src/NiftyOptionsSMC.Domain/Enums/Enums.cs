namespace NiftyOptionsSMC.Domain.Enums;

/// <summary>CE (Call European) or PE (Put European) leg of a strike row.</summary>
public enum OptionType
{
    CE,
    PE
}

/// <summary>Whether a tracked symbol is an index (NIFTY, BANKNIFTY, ...) or an F&amp;O-eligible equity.</summary>
public enum SymbolType
{
    Index,
    Equity
}

/// <summary>Contract tenor a symbol's ExpiryConventions row applies to (§3.7 / §6).</summary>
public enum ContractType
{
    Weekly,
    Monthly,
    Quarterly,
    HalfYearly
}

/// <summary>SMC/ICT structure event kinds detected by the structure engine (§8).</summary>
public enum SmcEventType
{
    BOS,
    CHoCH,
    OrderBlock,
    FairValueGap,
    LiquiditySweep,
    AmdPhase
}

/// <summary>Directional bias of an SMC structure event or a signal.</summary>
public enum Direction
{
    Bullish,
    Bearish
}

/// <summary>Signal taxonomy tiers (§9) — confluence is the highest-priority tier.</summary>
public enum SignalTier
{
    OiOnly,
    SmcOnly,
    Confluence
}

/// <summary>Alert delivery channels, all behind the shared IAlertChannel interface (§9).</summary>
public enum AlertChannel
{
    SignalR,
    DesktopToast,
    TelegramWebhook
}

/// <summary>Delivery/acknowledgement status of a dispatched alert.</summary>
public enum AlertAckStatus
{
    Sent,
    Failed,
    Acknowledged
}

/// <summary>Price/OI build-up matrix classification (§7.4).</summary>
public enum BuildUpType
{
    LongBuildUp,
    ShortCovering,
    ShortBuildUp,
    LongUnwinding
}

/// <summary>Candle timeframe used by the SMC engine (§8).</summary>
public enum Timeframe
{
    OneMinute,
    FiveMinute,
    FifteenMinute,
    OneHour,
    OneDay
}

/// <summary>
/// Volume Price Analysis signal classifications, per Anna Coulling's "A Complete Guide to
/// Volume Price Analysis" (which itself builds on Richard Wyckoff's methodology and Tom
/// Williams' VSA terminology). See Application.VolumePriceAnalysis.VolumePriceAnalyzer for
/// each pattern's precise detection rule and the honest caveats on how this build derives
/// the underlying bars.
/// </summary>
public enum VpaSignalType
{
    /// <summary>No distinctive VPA pattern on this bar.</summary>
    None,

    /// <summary>Narrow-spread up bar on low volume — no real buying interest behind the rise.</summary>
    NoDemand,

    /// <summary>Narrow-spread down bar on low volume — no real selling pressure behind the decline.</summary>
    NoSupply,

    /// <summary>Wide-spread, high-volume down bar closing well off its lows — buying absorbing supply.</summary>
    StoppingVolume,

    /// <summary>Wide-spread, ultra-high-volume up bar — buying effort reaching exhaustion.</summary>
    BuyingClimax,

    /// <summary>Wide-spread, ultra-high-volume down bar closing at its lows — selling effort reaching exhaustion.</summary>
    SellingClimax,

    /// <summary>Price pierces a recent high but closes back in the lower part of its range — distribution.</summary>
    Upthrust,

    /// <summary>Price pierces a recent low but closes back in the upper part of its range — accumulation.</summary>
    Spring,

    /// <summary>High volume (effort) producing only a narrow spread (result) — absorption, per Wyckoff's Law of Effort vs. Result.</summary>
    EffortVsResultDivergence,

    /// <summary>Low-volume probe at/through a recent low that fails to attract further selling — supply has dried up.</summary>
    Test
}
