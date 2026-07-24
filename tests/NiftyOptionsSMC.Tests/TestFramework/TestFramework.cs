using System.Globalization;

namespace NiftyOptionsSMC.Tests.TestFramework;

/// <summary>Thrown by <see cref="Assert"/> helpers to signal a failed assertion within a test case.</summary>
public sealed class TestFailureException(string message) : Exception(message);

/// <summary>
/// Minimal assertion helpers. This project intentionally has no xunit/NUnit/MSTest
/// reference — §5 of the build spec calls for "a custom lightweight test runner (no
/// heavyweight framework dependency)", which also sidesteps this sandbox's lack of NuGet
/// access (see /docs/BUILD-NOTES.md).
/// </summary>
public static class Assert
{
    public static void AreEqual(double expected, double actual, double tolerance, string? message = null)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new TestFailureException(
                $"{message ?? "Values differ"}: expected {expected.ToString(CultureInfo.InvariantCulture)}, " +
                $"actual {actual.ToString(CultureInfo.InvariantCulture)}, tolerance {tolerance.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    public static void AreEqual<T>(T expected, T actual, string? message = null)
    {
        if (!Equals(expected, actual))
            throw new TestFailureException($"{message ?? "Values differ"}: expected {expected}, actual {actual}");
    }

    public static void IsTrue(bool condition, string? message = null)
    {
        if (!condition) throw new TestFailureException(message ?? "Expected condition to be true");
    }

    public static void IsFalse(bool condition, string? message = null)
    {
        if (condition) throw new TestFailureException(message ?? "Expected condition to be false");
    }

    public static void Throws<TException>(Action action, string? message = null) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new TestFailureException($"{message ?? "Wrong exception type"}: expected {typeof(TException).Name}, got {ex.GetType().Name} ({ex.Message})");
        }

        throw new TestFailureException(message ?? $"Expected {typeof(TException).Name} to be thrown, but nothing was thrown");
    }
}

/// <summary>One named, executable test case.</summary>
public sealed record TestCase(string Name, Action Execute);

/// <summary>A named group of test cases, printed as one block in the console report.</summary>
public sealed class TestSuite(string name)
{
    private readonly List<TestCase> _cases = [];

    public string Name { get; } = name;
    public IReadOnlyList<TestCase> Cases => _cases;

    public void Add(string name, Action execute) => _cases.Add(new TestCase(name, execute));
}

/// <summary>
/// Runs every registered <see cref="TestSuite"/>, prints a PASS/FAIL line per case plus a
/// final summary, and returns a process exit code (0 = all green, 1 = at least one failure)
/// suitable for CI gating.
/// </summary>
public sealed class TestRunner
{
    private readonly List<TestSuite> _suites = [];

    public void AddSuite(TestSuite suite) => _suites.Add(suite);

    public int RunAll()
    {
        int passed = 0;
        int failed = 0;
        var failures = new List<(string Suite, string Case, string Reason)>();

        foreach (var suite in _suites)
        {
            Console.WriteLine($"== {suite.Name} ==");
            foreach (var testCase in suite.Cases)
            {
                try
                {
                    testCase.Execute();
                    Console.WriteLine($"  [PASS] {testCase.Name}");
                    passed++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  [FAIL] {testCase.Name}: {ex.Message}");
                    failures.Add((suite.Name, testCase.Name, ex.Message));
                    failed++;
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{passed} passed, {failed} failed, {passed + failed} total");

        if (failed > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Failures:");
            foreach (var f in failures)
                Console.WriteLine($"  {f.Suite} / {f.Case}: {f.Reason}");
        }

        return failed == 0 ? 0 : 1;
    }
}
