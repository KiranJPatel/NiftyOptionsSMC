using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Domain.ValueObjects;

namespace NiftyOptionsSMC.Application.OiAnalytics;

/// <summary>
/// Inputs to the Black-Scholes-Merton model. All rates/volatility are decimals, not
/// percentages (e.g. 13.42% IV from NSE must be passed in as 0.1342, not 13.42 — NSE's
/// <c>impliedVolatility</c> field is a percentage and must be converted by the caller).
/// </summary>
/// <param name="SpotPrice">Current underlying value.</param>
/// <param name="StrikePrice">Option strike.</param>
/// <param name="TimeToExpiryYears">
/// Time to expiry in years. Convention used throughout this platform: calendar days to
/// expiry divided by 365.0 (not a trading-day count) — documented here because Greeks are
/// sensitive to the day-count convention chosen.
/// </param>
/// <param name="RiskFreeRate">Continuously-compounded annual risk-free rate, e.g. 0.07 for 7%.</param>
/// <param name="DividendYield">
/// Continuous dividend yield, e.g. 0.012 for 1.2%. Pass 0.0 if pricing off the raw index
/// spot without a separate dividend-yield input; some desks instead price off the futures
/// price directly to sidestep dividend-yield estimation entirely — that is a valid
/// alternative calling convention (set SpotPrice to the forward/futures price and
/// DividendYield to RiskFreeRate so the (r-q) drift term cancels), not a different model.
/// </param>
/// <param name="Volatility">Annualized volatility as a decimal (e.g. 0.1342 for 13.42%).</param>
public readonly record struct BsmInputs(
    double SpotPrice,
    double StrikePrice,
    double TimeToExpiryYears,
    double RiskFreeRate,
    double DividendYield,
    double Volatility)
{
    public void Validate()
    {
        if (SpotPrice <= 0) throw new ArgumentOutOfRangeException(nameof(SpotPrice), "Spot price must be positive.");
        if (StrikePrice <= 0) throw new ArgumentOutOfRangeException(nameof(StrikePrice), "Strike price must be positive.");
        if (TimeToExpiryYears <= 0) throw new ArgumentOutOfRangeException(nameof(TimeToExpiryYears), "Time to expiry must be positive.");
        if (Volatility <= 0) throw new ArgumentOutOfRangeException(nameof(Volatility), "Volatility must be positive.");
    }
}

/// <summary>
/// §7.6 Option pricing and Greeks (verified constraint from §3.2, standard financial
/// convention for the model choice). NIFTY and BankNifty index options are
/// European-exercise, cash-settled instruments, so Black-Scholes-Merton is the correct
/// default model — a binomial (CRR) tree, as used by Soumya44444/NIFTY-Options-Analyzer,
/// is only actually necessary for American-exercise instruments, which Indian index
/// options are not. This platform must compute delta/gamma/theta/vega itself, since NSE's
/// endpoint reports none of them (§3.2) — feed the exchange-reported implied volatility in
/// as <see cref="BsmInputs.Volatility"/> for all Greek calculations.
/// </summary>
public static class BlackScholesMerton
{
    public const string ModelVersion = "BSM-1.0";

    public static double D1(BsmInputs x)
    {
        double sqrtT = Math.Sqrt(x.TimeToExpiryYears);
        return (Math.Log(x.SpotPrice / x.StrikePrice)
                + (x.RiskFreeRate - x.DividendYield + x.Volatility * x.Volatility / 2.0) * x.TimeToExpiryYears)
               / (x.Volatility * sqrtT);
    }

    public static double D2(BsmInputs x) => D1(x) - x.Volatility * Math.Sqrt(x.TimeToExpiryYears);

    public static double CallPrice(BsmInputs x)
    {
        x.Validate();
        double d1 = D1(x);
        double d2 = D2(x);
        return x.SpotPrice * Math.Exp(-x.DividendYield * x.TimeToExpiryYears) * NormCdf(d1)
             - x.StrikePrice * Math.Exp(-x.RiskFreeRate * x.TimeToExpiryYears) * NormCdf(d2);
    }

    public static double PutPrice(BsmInputs x)
    {
        x.Validate();
        double d1 = D1(x);
        double d2 = D2(x);
        return x.StrikePrice * Math.Exp(-x.RiskFreeRate * x.TimeToExpiryYears) * NormCdf(-d2)
             - x.SpotPrice * Math.Exp(-x.DividendYield * x.TimeToExpiryYears) * NormCdf(-d1);
    }

    public static double Price(BsmInputs x, OptionType type) =>
        type == OptionType.CE ? CallPrice(x) : PutPrice(x);

    /// <summary>
    /// Computes all four Greeks for one option leg. Theta is returned per-year (divide by
    /// 365.0 for the conventional "per calendar day" figure shown on most retail platforms).
    /// Vega is returned per 1.00 (100 percentage points) of volatility — divide by 100 for
    /// the conventional "per 1 vol point" figure.
    /// </summary>
    public static Greeks ComputeGreeks(BsmInputs x, OptionType type)
    {
        x.Validate();

        double d1 = D1(x);
        double d2 = D2(x);
        double sqrtT = Math.Sqrt(x.TimeToExpiryYears);
        double discountedDividendTerm = Math.Exp(-x.DividendYield * x.TimeToExpiryYears);
        double discountedRateTerm = Math.Exp(-x.RiskFreeRate * x.TimeToExpiryYears);
        double pdfD1 = NormPdf(d1);

        double delta = type == OptionType.CE
            ? discountedDividendTerm * NormCdf(d1)
            : -discountedDividendTerm * NormCdf(-d1);

        double gamma = discountedDividendTerm * pdfD1 / (x.SpotPrice * x.Volatility * sqrtT);

        double vega = x.SpotPrice * discountedDividendTerm * pdfD1 * sqrtT;

        double theta;
        if (type == OptionType.CE)
        {
            theta = -(x.SpotPrice * discountedDividendTerm * pdfD1 * x.Volatility) / (2.0 * sqrtT)
                    - x.RiskFreeRate * x.StrikePrice * discountedRateTerm * NormCdf(d2)
                    + x.DividendYield * x.SpotPrice * discountedDividendTerm * NormCdf(d1);
        }
        else
        {
            theta = -(x.SpotPrice * discountedDividendTerm * pdfD1 * x.Volatility) / (2.0 * sqrtT)
                    + x.RiskFreeRate * x.StrikePrice * discountedRateTerm * NormCdf(-d2)
                    - x.DividendYield * x.SpotPrice * discountedDividendTerm * NormCdf(-d1);
        }

        return new Greeks(delta, gamma, theta, vega, ModelVersion, DateTime.UtcNow);
    }

    /// <summary>
    /// Standard normal CDF via the Zelen &amp; Severo / Abramowitz-Stegun 26.2.17
    /// approximation (max error ≈ 7.5×10⁻⁸) — no external math library available in this
    /// zero-NuGet build, and this approximation is more than accurate enough for Greeks.
    /// </summary>
    public static double NormCdf(double x)
    {
        if (x < 0)
            return 1.0 - NormCdf(-x);

        const double a1 = 0.319381530;
        const double a2 = -0.356563782;
        const double a3 = 1.781477937;
        const double a4 = -1.821255978;
        const double a5 = 1.330274429;
        const double p = 0.2316419;

        double k = 1.0 / (1.0 + p * x);
        double poly = k * (a1 + k * (a2 + k * (a3 + k * (a4 + k * a5))));
        return 1.0 - NormPdf(x) * poly;
    }

    public static double NormPdf(double x) => Math.Exp(-x * x / 2.0) / Math.Sqrt(2.0 * Math.PI);
}

/// <summary>
/// §7.6 fallback IV solver: NSE's own IV should be used whenever present, and this solver
/// should only be invoked when that field is null or zero (illiquid deep-OTM strikes).
/// Newton-Raphson with a bisection fallback for robustness — Newton-Raphson can fail to
/// converge for deep ITM/OTM strikes where vega is near zero.
/// </summary>
public static class ImpliedVolatilitySolver
{
    public static double SolveFromPrice(
        double marketPrice,
        double spot,
        double strike,
        double timeToExpiryYears,
        double riskFreeRate,
        double dividendYield,
        OptionType type,
        double initialGuess = 0.20,
        double tolerance = 1e-6,
        int maxIterations = 100)
    {
        if (marketPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(marketPrice), "Market price must be positive to solve for IV.");

        double sigma = initialGuess;

        for (int i = 0; i < maxIterations; i++)
        {
            var inputs = new BsmInputs(spot, strike, timeToExpiryYears, riskFreeRate, dividendYield, sigma);
            double price = BlackScholesMerton.Price(inputs, type);
            double diff = price - marketPrice;

            if (Math.Abs(diff) < tolerance)
                return sigma;

            var greeks = BlackScholesMerton.ComputeGreeks(inputs, type);
            if (greeks.Vega < 1e-8)
                break; // Vega too small for Newton-Raphson to make progress — fall back to bisection.

            double nextSigma = sigma - diff / greeks.Vega;
            if (nextSigma <= 0 || double.IsNaN(nextSigma) || double.IsInfinity(nextSigma))
                break;

            sigma = nextSigma;
        }

        return SolveByBisection(marketPrice, spot, strike, timeToExpiryYears, riskFreeRate, dividendYield, type, tolerance, maxIterations);
    }

    private static double SolveByBisection(
        double marketPrice, double spot, double strike, double timeToExpiryYears,
        double riskFreeRate, double dividendYield, OptionType type,
        double tolerance, int maxIterations)
    {
        double low = 1e-4;
        double high = 5.0; // 500% annualized vol — comfortably above any realistic NIFTY/BankNifty IV.

        double PriceAt(double sigma) =>
            BlackScholesMerton.Price(new BsmInputs(spot, strike, timeToExpiryYears, riskFreeRate, dividendYield, sigma), type);

        double lowPrice = PriceAt(low);
        double highPrice = PriceAt(high);

        if (double.IsNaN(lowPrice) || double.IsNaN(highPrice) || (marketPrice < lowPrice && marketPrice < highPrice) || (marketPrice > lowPrice && marketPrice > highPrice))
        {
            // Market price is outside what any volatility in [low, high] can produce
            // (e.g. a stale/crossed quote) — return the closest bound rather than throwing,
            // so a single bad tick doesn't take down a whole snapshot's Greek computation.
            return Math.Abs(marketPrice - lowPrice) < Math.Abs(marketPrice - highPrice) ? low : high;
        }

        for (int i = 0; i < maxIterations; i++)
        {
            double mid = (low + high) / 2.0;
            double midPrice = PriceAt(mid);
            double diff = midPrice - marketPrice;

            if (Math.Abs(diff) < tolerance)
                return mid;

            if ((diff > 0) == (lowPrice - marketPrice > 0))
                low = mid;
            else
                high = mid;
        }

        return (low + high) / 2.0;
    }
}
