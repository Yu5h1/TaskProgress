// Tests the folder menu without starting the Viewer or touching the system clipboard.
using TaskProgress;

internal static class ShowTests
{
    internal static void Run()
    {
        const string scope = "declared-scope";
        var root = Path.Combine(Path.GetTempPath(), $"task-progress-show-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var originalHome = Environment.GetEnvironmentVariable("TASK_PROGRESS_HOME");
        try
        {
            Environment.SetEnvironmentVariable("TASK_PROGRESS_HOME", root);
            var store = new ScopeStore(Path.Combine(root, "scopes.json"));
            CheckShowScopes(root);
            Check(!File.Exists(store.ConfigPath), "Show Scopes registered the selected folder");
            var reportFolder = CreateReport(root, "Report Folder", scope);
            var clipboard = new List<string>();
            var exit = TaskProgress.Program.RunAsync(["copy-url", reportFolder], default,
                copyText: clipboard.Add).GetAwaiter().GetResult();
            Check(exit == 0 && clipboard.SequenceEqual(["http://127.0.0.1:8001/?scope=declared-scope"]),
                "Copy URL must copy only the Viewer URL for the declared scope");
            Check(!File.Exists(store.ConfigPath), "Copy URL must not register a scope");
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

            foreach (string[] args in new string[][] { ["copy-url"], ["copy-url", missing],
                ["copy-url", invalid], ["copy-url", reportFolder, "--browser"] })
            {
                try
                {
                    TaskProgress.Program.RunAsync(args, default, copyText: clipboard.Add).GetAwaiter().GetResult();
                    throw new InvalidOperationException("Copy URL accepted invalid input");
                }
                catch (CliException) { }
            }
            Check(clipboard.Count == 1 && File.ReadAllText(store.ConfigPath) == originalRegistry,
                "Rejected copy must leave the clipboard and registered scopes untouched");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TASK_PROGRESS_HOME", originalHome);
            Directory.Delete(root, recursive: true);
        }

        Console.WriteLine("Show, Show Scopes and Copy URL checks passed; no service launched or clipboard changed.");
    }

    private static void CheckShowScopes(string folderWithoutReport)
    {
        var calls = 0;
        Task<TrayHostLauncher.InvocationResult> Invoke(IReadOnlyList<string> args, CancellationToken token)
        {
            calls++;
            Check(args.SequenceEqual(["start", "--browser"]), "Show Scopes must open the unfiltered Viewer");
            return Task.FromResult(new TrayHostLauncher.InvocationResult(false, ""));
        }

        foreach (string[] args in new string[][] { ["show-scopes"], ["show-scopes", folderWithoutReport] })
        {
            var exit = TaskProgress.Program.RunAsync(args, default, invokeTray: Invoke).GetAwaiter().GetResult();
            Check(exit == 0, "Show Scopes failed without a local report");
        }
        foreach (string[] args in new string[][] { ["show-scopes", "--no-browser"], ["show-scopes", folderWithoutReport, "extra"] })
        {
            try
            {
                TaskProgress.Program.RunAsync(args, default, invokeTray: Invoke).GetAwaiter().GetResult();
                throw new InvalidOperationException("Show Scopes accepted unexpected arguments");
            }
            catch (CliException) { }
        }
        Check(calls == 2, "Show Scopes must invoke the tray once per valid request");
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
