using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class BlackScholesMertonTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§7.6 Black-Scholes-Merton");

        suite.Add("Call price matches Hull's textbook reference example (S=42,K=40,r=10%,sigma=20%,T=0.5,q=0) ≈ 4.76", () =>
        {
            var inputs = new BsmInputs(SpotPrice: 42, StrikePrice: 40, TimeToExpiryYears: 0.5, RiskFreeRate: 0.10, DividendYield: 0.0, Volatility: 0.20);
            double call = BlackScholesMerton.CallPrice(inputs);
            Assert.AreEqual(4.76, call, tolerance: 0.02);
        });

        suite.Add("Put-call parity holds with zero dividend yield: C - P = S - K*e^(-rT)", () =>
        {
            var inputs = new BsmInputs(SpotPrice: 42, StrikePrice: 40, TimeToExpiryYears: 0.5, RiskFreeRate: 0.10, DividendYield: 0.0, Volatility: 0.20);
            double call = BlackScholesMerton.CallPrice(inputs);
            double put = BlackScholesMerton.PutPrice(inputs);
            double expected = inputs.SpotPrice - inputs.StrikePrice * Math.Exp(-inputs.RiskFreeRate * inputs.TimeToExpiryYears);
            Assert.AreEqual(expected, call - put, tolerance: 1e-6);
        });

        suite.Add("Put-call parity holds with a non-zero dividend yield", () =>
        {
            // Representative NIFTY-scale inputs: spot 24800, ATM strike, ~7% risk-free, ~1.2% yield, ~13% IV, 2 weeks to expiry.
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 24800, TimeToExpiryYears: 14.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: 0.1342);
            double call = BlackScholesMerton.CallPrice(inputs);
            double put = BlackScholesMerton.PutPrice(inputs);
            double expected = inputs.SpotPrice * Math.Exp(-inputs.DividendYield * inputs.TimeToExpiryYears)
                            - inputs.StrikePrice * Math.Exp(-inputs.RiskFreeRate * inputs.TimeToExpiryYears);
            Assert.AreEqual(expected, call - put, tolerance: 1e-6);
        });

        suite.Add("Call delta is in (0,1) and put delta is in (-1,0)", () =>
        {
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 24800, TimeToExpiryYears: 14.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: 0.1342);
            var callGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.CE);
            var putGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.PE);

            Assert.IsTrue(callGreeks.Delta is > 0 and < 1, $"call delta {callGreeks.Delta} out of (0,1)");
            Assert.IsTrue(putGreeks.Delta is > -1 and < 0, $"put delta {putGreeks.Delta} out of (-1,0)");
        });

        suite.Add("Delta parity identity: delta_call - delta_put = e^(-qT)", () =>
        {
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 25200, TimeToExpiryYears: 7.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: 0.15);
            var callGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.CE);
            var putGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.PE);
            double expected = Math.Exp(-inputs.DividendYield * inputs.TimeToExpiryYears);
            Assert.AreEqual(expected, callGreeks.Delta - putGreeks.Delta, tolerance: 1e-9);
        });

        suite.Add("Gamma and Vega are identical for calls and puts at the same strike", () =>
        {
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 24600, TimeToExpiryYears: 21.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: 0.18);
            var callGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.CE);
            var putGreeks = BlackScholesMerton.ComputeGreeks(inputs, OptionType.PE);
            Assert.AreEqual(callGreeks.Gamma, putGreeks.Gamma, tolerance: 1e-12);
            Assert.AreEqual(callGreeks.Vega, putGreeks.Vega, tolerance: 1e-9);
        });

        suite.Add("NormCdf(0) = 0.5 and NormCdf is antisymmetric", () =>
        {
            Assert.AreEqual(0.5, BlackScholesMerton.NormCdf(0), tolerance: 1e-9);
            Assert.AreEqual(1.0, BlackScholesMerton.NormCdf(2.0) + BlackScholesMerton.NormCdf(-2.0), tolerance: 1e-9);
        });

        suite.Add("NormCdf(1.96) ≈ 0.975 (standard 95% two-tailed z-value)", () =>
        {
            Assert.AreEqual(0.9750, BlackScholesMerton.NormCdf(1.96), tolerance: 1e-4);
        });

        suite.Add("Implied volatility solver round-trips a known sigma from its own BSM price", () =>
        {
            var trueSigma = 0.1650;
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 24900, TimeToExpiryYears: 10.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: trueSigma);
            double price = BlackScholesMerton.CallPrice(inputs);

            double solvedSigma = ImpliedVolatilitySolver.SolveFromPrice(
                marketPrice: price,
                spot: inputs.SpotPrice,
                strike: inputs.StrikePrice,
                timeToExpiryYears: inputs.TimeToExpiryYears,
                riskFreeRate: inputs.RiskFreeRate,
                dividendYield: inputs.DividendYield,
                type: OptionType.CE);

            Assert.AreEqual(trueSigma, solvedSigma, tolerance: 1e-4);
        });

        suite.Add("Implied volatility solver round-trips for a deep-OTM put via bisection fallback", () =>
        {
            var trueSigma = 0.22;
            var inputs = new BsmInputs(SpotPrice: 24800, StrikePrice: 22000, TimeToExpiryYears: 5.0 / 365.0, RiskFreeRate: 0.07, DividendYield: 0.012, Volatility: trueSigma);
            double price = BlackScholesMerton.PutPrice(inputs);

            double solvedSigma = ImpliedVolatilitySolver.SolveFromPrice(
                marketPrice: price,
                spot: inputs.SpotPrice,
                strike: inputs.StrikePrice,
                timeToExpiryYears: inputs.TimeToExpiryYears,
                riskFreeRate: inputs.RiskFreeRate,
                dividendYield: inputs.DividendYield,
                type: OptionType.PE);

            Assert.AreEqual(trueSigma, solvedSigma, tolerance: 1e-3);
        });

        return suite;
    }
}
