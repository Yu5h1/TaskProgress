using System.Net.Sockets;
using System.Text.Json;
using TaskProgress;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--endpoint-discovery-only")) { await EndpointDiscoveryTests.RunAsync(); return 0; }
        if (args.Contains("--service-identity-only")) { ServiceIdentityTests.Run(); return 0; }
        if (args.Contains("--tray-launcher-only")) { await TrayHostLauncherTests.RunAsync(); return 0; }
        if (args.Contains("--open-pin-only")) { OpenPinTests.Run(); return 0; }
        if (args.Contains("--show-only")) { ShowTests.Run(); return 0; }
        if (args.Contains("--document-open-only")) { await DocumentOpenTests.RunAsync(); return 0; }
        if (args.Contains("--schedule-only")) { ScheduleModelTests.Run(); return 0; }
        if (args.Contains("--modules-only")) { ModuleDependencyTests.Run(); ModuleRefreshTests.Run(); CostEstimationTests.Run(); TimeAnalysisTests.Run(); return 0; }
        if (args.Contains("--decisions-only")) { DecisionTests.Run(); DecisionSourceTests.Run(); return 0; }
        if (args.Contains("--time-only"))
        {
            TimeAnalysisTests.Run();
            Console.WriteLine("Time and scope isolation checks passed; no service launched.");
            return 0;
        }
        if (args.Contains("--worker-only"))
        {
            WorkerTests.Run();
            Console.WriteLine("Worker checks passed; no tray or service launched.");
            return 0;
        }
        ReportModuleTests.Run();
        CostEstimationTests.Run();
        WorkerTests.Run();
        ShowTests.Run();
        ModuleDependencyTests.Run();
        TimeAnalysisTests.Run();
        await DocumentOpenTests.RunAsync();

        if (args.Contains("--pure"))
        {
            Console.WriteLine("Pure suites passed. Skipped the launcher scenario, which starts a real service.");
            return 0;
        }

        var originalHome = Environment.GetEnvironmentVariable("TASK_PROGRESS_HOME");
        var testHome = Path.Combine(
            Path.GetTempPath(),
            $"task-progress-launcher-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testHome);
        Environment.SetEnvironmentVariable("TASK_PROGRESS_HOME", testHome);

        var port = ReservePort();
        var settings = LauncherSettings.Create(port);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var root = settings.ViewerRoot;
            var repositoryRoot = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("Viewer root has no repository parent");
            Equal("viewer", Path.GetFileName(root), "Launcher did not discover the viewer directory");
            True(File.Exists(settings.EditHostScript), "TaskProgress edit host was not discovered");
            True(File.Exists(settings.ReportSchema), "TaskProgress report schema was not discovered");
            Equal(
                "bonghuo-vr",
                ScopeId.FromFolderName(Path.Combine(testHome, "BonghuoVR")),
                "Folder name was not converted to kebab-case scope");

            var derivedFolder = Path.Combine(testHome, "BonghuoVR");
            Directory.CreateDirectory(derivedFolder);
            var reportSource = await File.ReadAllTextAsync(
                Path.Combine(repositoryRoot, "reports", "example", "report.json"),
                cancellation.Token);
            await File.WriteAllTextAsync(
                Path.Combine(derivedFolder, "report.json"),
                reportSource.Replace(
                    "\"scope_id\": \"example\"",
                    "\"scope_id\": \"bonghuo-vr\"",
                    StringComparison.Ordinal),
                cancellation.Token);
            var store = new ScopeStore(Path.Combine(testHome, "derived-scopes.json"));
            Equal("bonghuo-vr", store.Add(derivedFolder), "Derived scope was not returned");
            Equal(
                Path.GetFullPath(derivedFolder),
                store.Resolve("bonghuo-vr"),
                "Derived scope was not persisted");

            var secondFolder = Path.Combine(testHome, "UnityProject");
            Directory.CreateDirectory(secondFolder);
            await File.WriteAllTextAsync(
                Path.Combine(secondFolder, "report.json"),
                reportSource.Replace(
                    "\"scope_id\": \"example\"",
                    "\"scope_id\": \"sample-unity-project\"",
                    StringComparison.Ordinal),
                cancellation.Token);

            var estimateOnly = TimeAnalysisGenerator.Generate(
                derivedFolder,
                DateTimeOffset.Parse("2026-07-24T21:30:00+08:00"));
            False(TimeAnalysisGenerator.HasInputs(derivedFolder),
                "Generated output was mistaken for analyzer input");
            False(estimateOnly.DeadlineIncluded, "Default analysis unexpectedly created a deadline");
            // The shipped example report declares no estimates, so its analysis
            // totals nothing and says so. TimeAnalysisTests owns the exclusion
            // rule itself; what this fixture adds is that the public demo report
            // reads as uncovered rather than carrying a substituted default.
            Equal(0, estimateOnly.TotalEstimatedMinutes, "The example report totalled unestimated leaves");
            Equal("none", estimateOnly.EstimateCoverage, "The example report did not read as uncovered");
            var estimateOnlyJson = await File.ReadAllTextAsync(
                estimateOnly.OutputPath,
                cancellation.Token);
            False(
                HasDeadline(estimateOnlyJson),
                "Estimate-only analysis serialized a deadline");

            await File.WriteAllTextAsync(
                Path.Combine(secondFolder, "time.config.json"),
                """
                {
                  "schema_version": "0.2",
                  "scope_id": "sample-unity-project",
                  "updated_at": "2026-07-24T20:00:00+08:00",
                  "timezone": "Asia/Taipei",
                  "standard_allocation": {
                    "total_minutes_per_day": 1440,
                    "sleep_minutes_per_day": 480,
                    "life_minutes_per_day": 480,
                    "other_unavailable_minutes_per_day": 0,
                    "capacity_minutes_per_executor_day": 480,
                    "working_weekdays": [1, 2, 3, 4, 5],
                    "workday_start_local": "09:00",
                    "workday_end_local": "17:00"
                  },
                  "project": {
                    "executor_count": 1,
                    "not_before": "2026-07-20",
                    "delivery_at": "2026-08-01T00:00:00+08:00",
                    "capacity_exceptions": [
                      {
                        "date": "2026-07-29",
                        "available_minutes": 0,
                        "reason": "private reason",
                        "public_label": "休假"
                      }
                    ]
                  },
                  "estimate_defaults": {
                    "unplanned_item_likely_minutes": 480,
                    "unplanned_item_confidence": "low",
                    "allow_range": true
                  },
                  "estimate_resolution": {
                    "automatic_source_order": ["historical", "ai", "default"],
                    "manual_resolution": "final_override",
                    "preserve_history": true
                  },
                  "execution_calibration": {
                    "initial_factor": 1.0,
                    "prior_equivalent_samples": 10,
                    "automatic_adjustment": false
                  },
                  "urgency_thresholds": {
                    "on_track_max_pressure_ratio": 1.1,
                    "at_risk_max_pressure_ratio": 1.5
                  },
                  "display": {
                    "project_day_rounding": "ceiling",
                    "item_unit": "hour"
                  }
                }
                """,
                cancellation.Token);
            // The deadline engine needs demand to weigh capacity against. It used
            // to get that from the default substituted for every unestimated
            // leaf; with that gone the two pending items carry declared
            // estimates instead, so the figures below rest on stated work.
            await File.WriteAllTextAsync(
                Path.Combine(secondFolder, "time.estimates.json"),
                """
                {
                  "schema_version": "0.2",
                  "scope_id": "sample-unity-project",
                  "updated_at": "2026-07-24T12:00:00+08:00",
                  "estimates": [
                    {
                      "estimate_id": "estimate-build-deployment-artifact",
                      "task_id": "pages-deployment",
                      "item_id": "build-deployment-artifact",
                      "active": true,
                      "contributors": [{ "kind": "human_estimate" }],
                      "likely_minutes": 480,
                      "confidence": "medium",
                      "human_confirmed": true,
                      "estimated_at": "2026-07-24T12:00:00+08:00"
                    },
                    {
                      "estimate_id": "estimate-verify-public-separation",
                      "task_id": "pages-deployment",
                      "item_id": "verify-public-separation",
                      "active": true,
                      "contributors": [{ "kind": "human_estimate" }],
                      "likely_minutes": 480,
                      "confidence": "medium",
                      "human_confirmed": true,
                      "estimated_at": "2026-07-24T12:00:00+08:00"
                    }
                  ]
                }
                """,
                cancellation.Token);
            True(TimeAnalysisGenerator.HasInputs(secondFolder),
                "time.config.json did not enable automatic analysis");
            var deadlineAnalysis = TimeAnalysisGenerator.Generate(
                secondFolder,
                DateTimeOffset.Parse("2026-07-24T17:00:00+08:00"));
            True(deadlineAnalysis.DeadlineIncluded, "Configured deadline was not generated");
            var deadlineJson = await File.ReadAllTextAsync(
                deadlineAnalysis.OutputPath,
                cancellation.Token);
            True(HasDeadline(deadlineJson), "Deadline analysis omitted summary.deadline");
            Equal(
                "deterministic-capacity-feasibility",
                ReadMethodName(deadlineJson),
                "Deadline analysis did not use the v0.3 capacity method");
            Equal(
                960d,
                ReadSummaryNumber(deadlineJson, "remaining_estimated_minutes"),
                "Remaining demand did not sum the two pending estimates");
            Equal(
                "on_track",
                ReadDeadlineString(deadlineJson, "urgency"),
                "Feasible remaining demand should remain on track");
            False(deadlineJson.Contains("private reason", StringComparison.Ordinal),
                "Private capacity reason leaked into the public analysis");
            True(HasPublicLabel(deadlineJson, "休假"),
                "Approved public capacity label was not projected");

            var firstReport = ReportFolder.Load(derivedFolder);
            var secondReport = ReportFolder.Load(secondFolder);
            var timeReport = ReportFolder.Load(Path.Combine(repositoryRoot, "reports", "example"));
            True(
                timeReport.HasArtifact(TimeReportModuleProvider.AnalysisFileName),
                "Example time analysis was not discovered");

            // An absent module manifest is the normal case and must stay
            // silent: every report predating the extension-module system has
            // none.
            True(
                !firstReport.HasArtifact(CoreReportModuleProvider.ManifestFileName),
                "A report with no report.modules.json reported one anyway");

            var manifestFolder = Path.Combine(testHome, "ManifestReport");
            Directory.CreateDirectory(manifestFolder);
            await File.WriteAllTextAsync(
                Path.Combine(manifestFolder, "report.json"),
                reportSource,
                cancellation.Token);
            var manifestReportId = ReportFolder.Load(manifestFolder).ReportId;
            var manifestSource =
                $$"""
                {
                  "schema_version": "0.1",
                  "report_id": "{{manifestReportId}}",
                  "scope_id": "example",
                  "modules": [
                    {
                      "id": "time",
                      "type": "taskprogress.time",
                      "source": "time.analysis.json",
                      "optional": true,
                      "visibility": "local"
                    }
                  ]
                }
                """;
            await File.WriteAllTextAsync(
                Path.Combine(manifestFolder, "report.modules.json"),
                manifestSource,
                cancellation.Token);
            True(
                ReportFolder.Load(manifestFolder).HasArtifact(CoreReportModuleProvider.ManifestFileName),
                "A valid report.modules.json was not discovered");

            // The manifest versions independently of report.json: its 0.1 is
            // not one of the report's 1.0/1.1, and checking it against the
            // report's list would reject every valid manifest.
            await File.WriteAllTextAsync(
                Path.Combine(manifestFolder, "report.modules.json"),
                manifestSource.Replace(
                    "\"schema_version\": \"0.1\"",
                    "\"schema_version\": \"9.9\"",
                    StringComparison.Ordinal),
                cancellation.Token);
            var manifestVersionRejected = false;
            try
            {
                ReportFolder.Load(manifestFolder);
            }
            catch (CliException)
            {
                manifestVersionRejected = true;
            }
            True(manifestVersionRejected, "CLI reader accepted an unsupported manifest schema_version");

            // Identity must agree with report.json, or the manifest is not
            // describing this report.
            await File.WriteAllTextAsync(
                Path.Combine(manifestFolder, "report.modules.json"),
                manifestSource.Replace(
                    "\"scope_id\": \"example\"",
                    "\"scope_id\": \"another-scope\"",
                    StringComparison.Ordinal),
                cancellation.Token);
            var manifestScopeRejected = false;
            try
            {
                ReportFolder.Load(manifestFolder);
            }
            catch (CliException)
            {
                manifestScopeRejected = true;
            }
            True(manifestScopeRejected, "CLI reader accepted a manifest whose scope_id disagrees with report.json");

            var taggedFolder = Path.Combine(testHome, "TaggedReport");
            Directory.CreateDirectory(taggedFolder);
            await File.WriteAllTextAsync(
                Path.Combine(taggedFolder, "report.json"),
                reportSource
                    .Replace(
                        "\"schema_version\": \"1.0\"",
                        "\"schema_version\": \"1.1\"",
                        StringComparison.Ordinal)
                    .Replace(
                        "\"scope_id\": \"example\"",
                        "\"scope_id\": \"tagged-report\"",
                        StringComparison.Ordinal),
                cancellation.Token);
            Equal(
                "tagged-report",
                ReportFolder.Load(taggedFolder).Scope,
                "CLI reader rejected a schema 1.1 report");

            var unsupportedFolder = Path.Combine(testHome, "UnsupportedReport");
            Directory.CreateDirectory(unsupportedFolder);
            await File.WriteAllTextAsync(
                Path.Combine(unsupportedFolder, "report.json"),
                reportSource.Replace(
                    "\"schema_version\": \"1.0\"",
                    "\"schema_version\": \"2.0\"",
                    StringComparison.Ordinal),
                cancellation.Token);
            var unsupportedRejected = false;
            try
            {
                ReportFolder.Load(unsupportedFolder);
            }
            catch (CliException)
            {
                unsupportedRejected = true;
            }
            True(unsupportedRejected, "CLI reader accepted an unsupported schema_version");

            int firstProcessId;
            using (var first = await LocalWebServiceClient.EnsureAsync(settings, cancellation.Token))
            {
                await first.RegisterReportAsync(firstReport, cancellation.Token);
                Equal(
                    new Uri(settings.BaseUri, "?scope=bonghuo-vr"),
                    first.BuildViewerUri(firstReport),
                    "Launcher Viewer URL should rely on local scope auto-loading");
                firstProcessId = first.State.ProcessId;
            }

            using (var second = await LocalWebServiceClient.EnsureAsync(settings, cancellation.Token))
            {
                await second.RegisterReportAsync(secondReport, cancellation.Token);
                await second.RegisterReportAsync(timeReport, cancellation.Token);
                ScopeCatalog.Write(settings.ScopeCatalogFile, [firstReport, secondReport, timeReport]);
                await second.RegisterScopeCatalogAsync(settings.ScopeCatalogFile, cancellation.Token);
                Equal(firstProcessId, second.State.ProcessId, "Launcher created a second service process");

                using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
                var firstJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, "reports/bonghuo-vr/report.json"),
                    cancellation.Token);
                var editHealthJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, "__taskprogress/v1/health"),
                    cancellation.Token);
                True(
                    editHealthJson.Contains("taskprogress-edit-host", StringComparison.Ordinal),
                    "TaskProgress edit host health was not available");
                var capabilityJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, "__taskprogress/v1/capabilities/bonghuo-vr"),
                    cancellation.Token);
                True(
                    capabilityJson.Contains("\"editable\":true", StringComparison.Ordinal),
                    "Registered scope did not expose local edit capability");
                var secondJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, "reports/sample-unity-project/report.json"),
                    cancellation.Token);
                Equal("bonghuo-vr", ReadScope(firstJson), "First scope route returned the wrong report");
                Equal(
                    "sample-unity-project",
                    ReadScope(secondJson),
                    "Second scope route returned the wrong report");
                var timeJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, "reports/example/time.analysis.json"),
                    cancellation.Token);
                Equal(
                    "example",
                    ReadScope(timeJson),
                    "Time analysis route returned the wrong scope");
                var catalogJson = await http.GetStringAsync(
                    new Uri(settings.BaseUri, ScopeCatalog.UrlPath.TrimStart('/')),
                    cancellation.Token);
                Equal(3, ReadCatalogCount(catalogJson), "Scope catalog returned the wrong count");
                False(catalogJson.Contains(root, StringComparison.OrdinalIgnoreCase),
                    "Scope catalog exposed a local folder path");

                await second.ShutdownAsync(cancellation.Token);
            }

            False(File.Exists(settings.StateFile), "Service state remained after shutdown");
            Console.WriteLine("TaskProgress Launcher integration passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            await StopServiceIfRunningAsync(settings);
            Environment.SetEnvironmentVariable("TASK_PROGRESS_HOME", originalHome);
            try
            {
                Directory.Delete(testHome, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string? ReadScope(string source)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement.GetProperty("scope_id").GetString();
    }

    private static int ReadCatalogCount(string source)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement.GetProperty("scopes").GetArrayLength();
    }

    private static bool HasDeadline(string source)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement
            .GetProperty("summary")
            .TryGetProperty("deadline", out _);
    }

    private static string? ReadMethodName(string source)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement
            .GetProperty("method")
            .GetProperty("name")
            .GetString();
    }

    private static double ReadSummaryNumber(string source, string property)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement
            .GetProperty("summary")
            .GetProperty(property)
            .GetDouble();
    }

    private static string? ReadDeadlineString(string source, string property)
    {
        using var document = JsonDocument.Parse(source);
        return document.RootElement
            .GetProperty("summary")
            .GetProperty("deadline")
            .GetProperty(property)
            .GetString();
    }

    private static bool HasPublicLabel(string source, string expected)
    {
        using var document = JsonDocument.Parse(source);
        var exceptions = document.RootElement
            .GetProperty("summary")
            .GetProperty("deadline")
            .GetProperty("schedule")
            .GetProperty("capacity_profile")
            .GetProperty("capacity_exceptions");
        return exceptions.EnumerateArray().Any(item =>
            item.TryGetProperty("public_label", out var label)
            && label.GetString() == expected);
    }

    private static async Task StopServiceIfRunningAsync(LauncherSettings settings)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var service = await LocalWebServiceClient.TryConnectAsync(
                settings,
                cleanup.Token);
            if (service is not null)
            {
                await service.ShutdownAsync(cleanup.Token);
            }
        }
        catch
        {
        }
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{message}: expected {expected}, actual {actual}");
        }
    }

    private static void False(bool value, string message)
    {
        if (value)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void True(bool value, string message)
    {
        if (!value)
        {
            throw new InvalidOperationException(message);
        }
    }
}
