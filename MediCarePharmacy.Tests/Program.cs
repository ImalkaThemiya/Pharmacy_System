namespace MediCarePharmacy.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool runIntegration = args.Any(a => a.Equals("--integration", StringComparison.OrdinalIgnoreCase));

        List<(string Name, bool Passed, string Details)> results = new();
        void Record(string name, bool passed, string details)
        {
            results.Add((name, passed, details));
            Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}{(passed ? string.Empty : $" -> {details}")}");
        }

        Console.WriteLine("=== MediCarePharmacy Member 02 Automated Test Suite ===");
        Console.WriteLine("\n-- Unit Tests (In-Memory, No Database Required) --");
        InventoryUnitTests.RunAllAsync(Record).GetAwaiter().GetResult();

        Console.WriteLine("\n-- WPF Layout & Binding Smoke Tests (1024x680 & 1440x900) --");
        WpfLayoutSmokeTests.RunAll(Record);

        if (runIntegration)
        {
            Console.WriteLine("\n-- Isolated MySQL Integration Tests (Database: medicare_pharmacy_test) --");
            IsolatedMySqlIntegrationTests.RunAllAsync(Record).GetAwaiter().GetResult();
        }
        else
        {
            Console.WriteLine("\n-- Isolated MySQL Integration Tests: SKIPPED (pass --integration to run against medicare_pharmacy_test) --");
        }

        int passedCount = results.Count(r => r.Passed);
        int failedCount = results.Count(r => !r.Passed);
        Console.WriteLine($"\nSummary: {passedCount} passed, {failedCount} failed, {results.Count} total executed.");
        return failedCount == 0 ? 0 : 1;
    }
}
