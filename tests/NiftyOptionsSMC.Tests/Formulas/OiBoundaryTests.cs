using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class OiBoundaryTests
{
    // Nine strikes, 100..180 step 10, reference = 140 (index 4). Chosen so refIndex-2=2 and
    // refIndex+4=8 both fall inside the range, exercising every offset in §7.3 including the
    // asymmetric CallItm (+4) / PutItm (-2) far-strike checks.
    //
    // idx  Strike  CallOI  CallChg  PutOI  PutChg
    //  0    100     500     +10      300    -5
    //  1    110     600     +20      350   -10
    //  2    120     700     +30     1000   -50   <- far strike for PutItm (ref-2)
    //  3    130     800     +40     1200   +60
    //  4    140     900     -20     1500   +70   <- reference
    //  5    150     850     -30     1300   +40
    //  6    160     800     -40     1000   +20   <- CallBoundary (ref+2)
    //  7    170     750     -10      800   +10
    //  8    180     100      +5       50    -2   <- far strike for CallItm (ref+4)
    private static List<StrikeOiRow> Fixture() =>
    [
        new(100, CallOpenInterest: 500, CallOiChange: 10, CallLastPrice: 50, PutOpenInterest: 300, PutOiChange: -5, PutLastPrice: 5),
        new(110, CallOpenInterest: 600, CallOiChange: 20, CallLastPrice: 45, PutOpenInterest: 350, PutOiChange: -10, PutLastPrice: 6),
        new(120, CallOpenInterest: 700, CallOiChange: 30, CallLastPrice: 40, PutOpenInterest: 1000, PutOiChange: -50, PutLastPrice: 8),
        new(130, CallOpenInterest: 800, CallOiChange: 40, CallLastPrice: 35, PutOpenInterest: 1200, PutOiChange: 60, PutLastPrice: 10),
        new(140, CallOpenInterest: 900, CallOiChange: -20, CallLastPrice: 30, PutOpenInterest: 1500, PutOiChange: 70, PutLastPrice: 15),
        new(150, CallOpenInterest: 850, CallOiChange: -30, CallLastPrice: 25, PutOpenInterest: 1300, PutOiChange: 40, PutLastPrice: 20),
        new(160, CallOpenInterest: 800, CallOiChange: -40, CallLastPrice: 20, PutOpenInterest: 1000, PutOiChange: 20, PutLastPrice: 25),
        new(170, CallOpenInterest: 750, CallOiChange: -10, CallLastPrice: 15, PutOpenInterest: 800, PutOiChange: 10, PutLastPrice: 30),
        new(180, CallOpenInterest: 100, CallOiChange: 5, CallLastPrice: 10, PutOpenInterest: 50, PutOiChange: -2, PutLastPrice: 35),
    ];

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§7.3 OI Boundary / Writer-Exit Signals");

        suite.Add("Reference strike resolves to the exact match at 140", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(140.0, result.ReferenceStrike, tolerance: 1e-9);
        });

        suite.Add("CallSum = ΔOI(140)+ΔOI(150)+ΔOI(160) = -20-30-40 = -90", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(-90L, result.CallSum);
        });

        suite.Add("PutSum = ΔOI(120)+ΔOI(130)+ΔOI(140) = -50+60+70 = 80", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(80L, result.PutSum);
        });

        suite.Add("Difference = CallSum - PutSum = -90 - 80 = -170", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(-170L, result.Difference);
        });

        suite.Add("CallBoundary = ΔOI two strikes above reference (160) = -40", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(-40L, result.CallBoundaryChange);
        });

        suite.Add("PutBoundary = ΔOI at the reference strike itself (140, put side) = +70", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(70L, result.PutBoundaryChange);
        });

        suite.Add("CallExits = true because CallSum<0 and CallBoundary<0", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.IsTrue(result.CallExits);
        });

        suite.Add("PutExits = false because PutSum>0 and PutBoundary>0", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.IsFalse(result.PutExits);
        });

        suite.Add("OI Upper Boundary = highest two Call OI strikes: 140 (900), 150 (850)", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(140.0, result.OiUpperBoundaryStrike, tolerance: 1e-9);
            Assert.AreEqual(900L, result.OiUpperBoundaryOi);
            Assert.AreEqual(150.0, result.OiSecondUpperBoundaryStrike, tolerance: 1e-9);
            Assert.AreEqual(850L, result.OiSecondUpperBoundaryOi);
        });

        suite.Add("OI Lower Boundary = highest two Put OI strikes: 140 (1500), 150 (1300)", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.AreEqual(140.0, result.OiLowerBoundaryStrike, tolerance: 1e-9);
            Assert.AreEqual(1500L, result.OiLowerBoundaryOi);
            Assert.AreEqual(150.0, result.OiSecondLowerBoundaryStrike, tolerance: 1e-9);
            Assert.AreEqual(1300L, result.OiSecondLowerBoundaryOi);
        });

        suite.Add("CallItm = false: far strike (180) has ratio 0.5 and non-negative ΔOI", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.IsFalse(result.CallItm);
        });

        suite.Add("PutItm = true: far strike (120) has negative put-side ΔOI", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 140);
            Assert.IsTrue(result.PutItm);
        });

        suite.Add("Reference strike snaps to nearest actual strike when not an exact match", () =>
        {
            var result = OiBoundaryCalculator.Calculate(Fixture(), referenceStrike: 141);
            Assert.AreEqual(140.0, result.ReferenceStrike, tolerance: 1e-9);
        });

        suite.Add("Non-ascending strikes throw", () =>
        {
            var badFixture = new List<StrikeOiRow>
            {
                new(140, 0, 0, 0, 0, 0, 0),
                new(120, 0, 0, 0, 0, 0, 0),
            };
            Assert.Throws<ArgumentException>(() => OiBoundaryCalculator.Calculate(badFixture, 130));
        });

        suite.Add("CallItm flips true when far-strike ΔOI turns negative", () =>
        {
            var mutated = Fixture();
            mutated[8] = mutated[8] with { CallOiChange = -1 };
            var result = OiBoundaryCalculator.Calculate(mutated, referenceStrike: 140);
            Assert.IsTrue(result.CallItm);
        });

        return suite;
    }
}
