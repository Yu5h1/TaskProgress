// Tests show preparation against an isolated registry without starting the Viewer.
using TaskProgress;

internal static class ShowTests
{
    internal static void Run()
    {
        const string scope = "declared-scope";
        var root = Path.Combine(Path.GetTempPath(), $"task-progress-show-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var store = new ScopeStore(Path.Combine(root, "scopes.json"));
            var reportFolder = CreateReport(root, "Report Folder", scope);
            var request = TaskProgress.Program.PrepareShowRequest([reportFolder], store);
            Check(request.Folder == reportFolder && request.ExpectedScope == scope,
                "Show must use the scope_id declared by the selected report");
            Check(request.OpenBrowser && request.Pin is null, "Show must request the report Viewer");
            Check(store.Resolve(scope) == reportFolder && store.List().Count == 1,
                "Show must persist exactly the declared scope");

            File.AppendAllText(store.ConfigPath, Environment.NewLine);
            var originalRegistry = File.ReadAllText(store.ConfigPath);
            var repeated = TaskProgress.Program.PrepareShowRequest([reportFolder], store);
            Check(repeated == request, "Showing the same report must reuse its scope");
            Check(File.ReadAllText(store.ConfigPath) == originalRegistry,
                "Showing an already registered report must preserve the existing registry");

            var conflict = CreateReport(root, "Conflicting Folder", scope);
            RejectWithoutChangingRegistry(conflict, store, originalRegistry);

            var missing = Directory.CreateDirectory(Path.Combine(root, "Missing Report")).FullName;
            RejectWithoutChangingRegistry(missing, store, originalRegistry);

            var invalid = Directory.CreateDirectory(Path.Combine(root, "Invalid Report")).FullName;
            File.WriteAllText(Path.Combine(invalid, "report.json"), "{ invalid");
            RejectWithoutChangingRegistry(invalid, store, originalRegistry);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        Console.WriteLine("Show registration checks passed; no service launched.");
    }

    private static string CreateReport(string root, string name, string scope)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.WriteAllText(Path.Combine(folder, "report.json"), $$"""
            {
              "schema_version": "1.0",
              "report_id": "show-test",
              "scope_id": "{{scope}}",
              "tasks": []
            }
            """);
        return folder;
    }

    private static void RejectWithoutChangingRegistry(string folder, ScopeStore store, string originalRegistry)
    {
        try
        {
            TaskProgress.Program.PrepareShowRequest([folder], store);
        }
        catch (CliException)
        {
            Check(File.ReadAllText(store.ConfigPath) == originalRegistry,
                $"Rejected show changed the scope registry: {folder}");
            return;
        }

        throw new InvalidOperationException($"Show accepted an invalid scope registration: {folder}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
