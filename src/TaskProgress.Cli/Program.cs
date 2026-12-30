using System.Diagnostics;
using System.Net;
using System.Text;

namespace TaskProgress;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        try
        {
            ConsoleEntry.Initialize(args);
            Console.OutputEncoding = Encoding.UTF8;
            // `checklist request` reads a JSON body from stdin when LocalWebService
            // pipes a browser's bridge message through the CLI. Without this,
            // Console.In decodes redirected stdin using the system ANSI codepage —
            // the same class of bug already found and fixed on the output side for
            // TrayHost (see .agents/build-notes.md) — which corrupts any non-ASCII
            // byte in the request body (Chinese `observed` text, in particular) and
            // desyncs the JSON parser. Only guarded for redirected stdin: setting it
            // unconditionally risks the console-codepage APIs on a real console.
            if (Console.IsInputRedirected)
            {
                Console.InputEncoding = Encoding.UTF8;
            }
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            return await RunAsync(args, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return 0;
        }
        catch (CliException error)
        {
            Console.Error.WriteLine($"錯誤：{error.Message}");
            ConsoleEntry.ShowStartupError(args, error.Message);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"未預期錯誤：{error.Message}");
            ConsoleEntry.ShowStartupError(args, error.Message);
            return 1;
        }
    }

    internal static async Task<int> RunAsync(
        string[] args,
        CancellationToken cancellationToken,
        Action<Uri>? openBrowser = null,
        Action<DocumentKind, string>? openDesktop = null,
        Action<string>? reportError = null,
        TimeSpan? probeTimeout = null,
        Action<string>? copyText = null,
        Func<IReadOnlyList<string>, CancellationToken, Task<TrayHostLauncher.InvocationResult>>? invokeTray = null)
    {
        if (args.Length == 0) args = ["start"];
        if (IsHelp(args[0]))
        {
            PrintHelp();
            return 0;
        }

        // Windows default-App activation passes only the selected file path;
        // it does not preserve the `checklist` command inserted by our own
        // Registry installer. Both activation forms must reach the same exact-
        // file validation and error-dialog boundary.
        if (DocumentOpenRouter.IsDirectActivation(args))
        {
            return DocumentOpenRouter.Run(
                args,
                null,
                openBrowser,
                openDesktop,
                reportError,
                probeTimeout,
                cancellationToken);
        }

        var store = new ScopeStore();
        if (Uri.TryCreate(args[0], UriKind.Absolute, out var activationUri)
            && string.Equals(activationUri.Scheme, ProtocolRegistration.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return await OpenThroughTrayAsync(ParseProtocolRequest(activationUri, store), cancellationToken, invokeTray);
        }

        switch (args[0].ToLowerInvariant())
        {
            case "protocol":
                return RunProtocolCommand(args[1..]);
            case "scope":
                return RunScopeCommand(args[1..], store);
            case "service":
                return await RunServiceCommandAsync(args[1..], cancellationToken);
            case "start":
                return await StartAsync(ParseStartRequest(args[1..]), cancellationToken, invokeTray);
            case "worker":
                return await WorkerCommand.RunAsync(store, cancellationToken);
            case "analyze":
                Analyze(ParseAnalyzeRequest(args[1..], store));
                return 0;
            case "report":
                return await ReportCommand.RunAsync(args[1..], store, cancellationToken);
            case "checklist":
                return ChecklistCommand.RunWithCallbacks(
                    args[1..],
                    openBrowser,
                    openDesktop is null ? null : path => openDesktop(DocumentKind.Checklist, path),
                    reportError,
                    probeTimeout);
            case "decisions":
                return DecisionCommand.Run(
                    args[1..],
                    openBrowser,
                    openDesktop is null ? null : path => openDesktop(DocumentKind.Decisions, path),
                    reportError,
                    probeTimeout);
            case "open":
                return await OpenThroughTrayAsync(ParseOpenRequest(args[1..], store), cancellationToken, invokeTray);
            case "show":
                return await OpenThroughTrayAsync(PrepareShowRequest(args[1..], store), cancellationToken, invokeTray);
            case "show-scopes":
                // Explorer supplies a folder even though the Viewer index is global.
                if (args.Length > 2 || (args.Length == 2 && !Directory.Exists(args[1])))
                    throw new CliException("用法：task-progress show-scopes [folder]");
                return await StartAsync(new StartRequest(OpenBrowser: true), cancellationToken, invokeTray);
            case "copy-url":
                var report = LoadReportFolder(args[1..], "copy-url");
                var url = LocalWebServiceClient.BuildViewerUri(
                    LauncherSettings.BuildBaseUri(LauncherSettings.DefaultPort), report.Scope, null);
                (copyText ?? ConsoleEntry.CopyToClipboard)(url.AbsoluteUri);
                return 0;
            default:
                return await OpenThroughTrayAsync(ParseOpenRequest(args, store), cancellationToken, invokeTray);
        }
    }

    private static int RunProtocolCommand(string[] args)
    {
        if (args.Length != 1)
        {
            throw new CliException("用法：task-progress protocol install|uninstall");
        }

        switch (args[0].ToLowerInvariant())
        {
            case "install":
                ProtocolRegistration.Install();
                Console.WriteLine("已為目前 Windows 使用者註冊 task-progress://。");
                Console.WriteLine("Chrome 書籤可使用：task-progress://open?scope=<scope-id>");
                return 0;
            case "uninstall":
                Console.WriteLine(ProtocolRegistration.Uninstall()
                    ? "已移除 task-progress:// 註冊。"
                    : "task-progress:// 尚未註冊。 ");
                return 0;
            default:
                throw new CliException("用法：task-progress protocol install|uninstall");
        }
    }

    internal static int RunScopeCommand(string[] args, ScopeStore store)
    {
        if (args.Length == 1 && string.Equals(args[0], "list", StringComparison.OrdinalIgnoreCase))
        {
            var scopes = store.List();
            if (scopes.Count == 0)
            {
                Console.WriteLine($"尚未登記本機 scope。設定檔：{store.ConfigPath}");
                return 0;
            }
            foreach (var item in scopes.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                Console.WriteLine($"{item.Key} -> {item.Value}");
            }
            return 0;
        }

        if (args.Length == 3 && string.Equals(args[0], "add", StringComparison.OrdinalIgnoreCase))
        {
            store.Add(args[1], args[2]);
            Console.WriteLine($"已登記 scope「{args[1]}」：{Path.GetFullPath(args[2])}");
            return 0;
        }

        if (args.Length == 2 && string.Equals(args[0], "add", StringComparison.OrdinalIgnoreCase))
        {
            var scope = store.Add(args[1]);
            Console.WriteLine($"已從資料夾名稱登記 scope「{scope}」：{Path.GetFullPath(args[1])}");
            return 0;
        }

        if (args.Length == 2 && string.Equals(args[0], "remove", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(store.Remove(args[1])
                ? $"已移除 scope「{args[1]}」。"
                : $"找不到 scope「{args[1]}」。");
            return 0;
        }

        throw new CliException(
            "用法：task-progress scope add <report-folder> | add <scope> <report-folder> | remove <scope> | list");
    }

    private static OpenRequest ParseProtocolRequest(Uri uri, ScopeStore store)
    {
        if (!string.Equals(uri.Host, "open", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliException("不支援的 task-progress protocol action。 ");
        }

        var scope = ReadQueryParameter(uri, "scope");
        scope = ScopeId.Validate(scope);
        return new OpenRequest(store.Resolve(scope), scope, true);
    }

    private static string? ReadQueryParameter(Uri uri, string name)
    {
        string? result = null;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var rawName = separator < 0 ? pair : pair[..separator];
            if (!string.Equals(WebUtility.UrlDecode(rawName), name, StringComparison.Ordinal))
            {
                continue;
            }

            if (result is not null)
            {
                throw new CliException($"{name} 不可重複指定。 ");
            }
            result = WebUtility.UrlDecode(separator < 0 ? string.Empty : pair[(separator + 1)..]);
        }
        return result;
    }

    private static ReportFolder LoadReportFolder(string[] args, string command)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith('-'))
            throw new CliException($"用法：task-progress {command} <report-folder>");

        var folder = Environment.ExpandEnvironmentVariables(args[0]);
        if (!Directory.Exists(folder))
            throw new CliException($"找不到報告資料夾：{folder}");

        return ReportFolder.Load(folder);
    }

    internal static OpenRequest PrepareShowRequest(string[] args, ScopeStore store)
    {
        var report = LoadReportFolder(args, "show");
        store.RegisterIfMissing(report);
        return new OpenRequest(report.DirectoryPath, report.Scope, true);
    }

    internal static OpenRequest ParseOpenRequest(string[] args, ScopeStore store)
    {
        string? folder = null;
        string? scope = null;
        var openBrowser = true;
        string? pin = null;

        for (var index = 0; index < args.Length; index++)
        {
            var value = args[index];
            switch (value.ToLowerInvariant())
            {
                case "--scope":
                    scope = ReadOptionValue(args, ref index, value);
                    break;
                case "--pin":
                    if (pin is not null) throw new CliException("--pin 不可重複指定。");
                    pin = ReadOptionValue(args, ref index, value);
                    if (string.IsNullOrWhiteSpace(pin)) throw new CliException("--pin 必須指定卡片 ID。");
                    break;
                case "--port":
                    throw new CliException("open 由 TrayHost 管理服務，不接受 --port。");
                case "--no-browser":
                case "--no-open":
                    openBrowser = false;
                    break;
                default:
                    if (value.StartsWith('-'))
                    {
                        throw new CliException($"不支援的選項：{value}");
                    }
                    if (folder is not null)
                    {
                        throw new CliException("只能指定一個 report folder。 ");
                    }
                    folder = value;
                    break;
            }
        }

        if (folder is not null && scope is not null)
        {
            throw new CliException("report folder 與 --scope 不可同時指定。 ");
        }
        if (scope is not null)
        {
            scope = ScopeId.Validate(scope);
            folder = store.Resolve(scope);
        }
        if (folder is null)
        {
            throw new CliException("請指定 report folder，或使用 --scope <scope-id>。 ");
        }

        return new OpenRequest(folder, scope, openBrowser, pin);
    }

    internal static StartRequest ParseStartRequest(string[] args)
    {
        var openBrowser = false;
        var observe = false;
        foreach (var value in args)
        {
            switch (value.ToLowerInvariant())
            {
                case "--browser":
                    openBrowser = true;
                    break;
                case "--console":
                    observe = true;
                    break;
                case "--no-browser":
                case "--no-open":
                    openBrowser = false;
                    break;
                case "--port":
                    throw new CliException("start 由 TrayHost 管理服務，不接受 --port。");
                default:
                    throw new CliException($"不支援的 start 選項：{value}");
            }
        }
        return new StartRequest(openBrowser, observe);
    }

    private static AnalyzeRequest ParseAnalyzeRequest(string[] args, ScopeStore store)
    {
        string? folder = null;
        string? scope = null;
        string? output = null;
        string? module = null;
        DateTimeOffset? asOf = null;
        for (var index = 0; index < args.Length; index++)
        {
            var value = args[index];
            switch (value.ToLowerInvariant())
            {
                case "--scope":
                    scope = ScopeId.Validate(ReadOptionValue(args, ref index, value));
                    break;
                case "--output":
                    output = ReadOptionValue(args, ref index, value);
                    break;
                case "--module":
                    module = ReadOptionValue(args, ref index, value);
                    break;
                case "--as-of":
                    var timestamp = ReadOptionValue(args, ref index, value);
                    if (!DateTimeOffset.TryParse(
                        timestamp,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.RoundtripKind,
                        out var parsed))
                    {
                        throw new CliException("--as-of 必須是包含時區的 ISO 8601 時間。");
                    }
                    asOf = parsed;
                    break;
                default:
                    if (value.StartsWith('-'))
                    {
                        throw new CliException($"不支援的 analyze 選項：{value}");
                    }
                    if (folder is not null)
                    {
                        throw new CliException("analyze 只能指定一個 report folder。");
                    }
                    folder = value;
                    break;
            }
        }
        if (folder is not null && scope is not null)
        {
            throw new CliException("report folder 與 --scope 不可同時指定。");
        }
        if (scope is not null) folder = store.Resolve(scope);
        folder ??= ".";
        return new AnalyzeRequest(folder, output, module, asOf);
    }

    /// <summary>
    ///   Explicit regeneration. Unlike the automatic refresh this does not
    ///   gate on <see cref="IAnalysisModule.HasInputs"/> — the reader asked
    ///   for it, so each module is given the chance to answer and returns null
    ///   only when it genuinely has nothing to produce.
    /// </summary>
    private static void Analyze(AnalyzeRequest request)
    {
        var modules = SelectAnalysisModules(request.Module);
        if (request.Output is not null && modules.Count != 1)
        {
            throw new CliException("--output 需要以 --module 指定單一模組。");
        }

        var produced = new List<(string Name, IReadOnlyList<string> Details)>();
        var names = modules.ToDictionary(module => module.Type, module => module.DisplayName);
        foreach (var result in AnalysisRefresh.Run(request.Folder, PlanAnalysisModules(modules), true,
            message => Console.Error.WriteLine($"警告：{message}"), request.AsOf, request.Output))
            produced.Add((names[result.ModuleType], result.Details));

        if (produced.Count == 0)
        {
            Console.WriteLine("沒有模組可分析此報告。");
            return;
        }

        foreach (var (name, details) in produced)
        {
            if (produced.Count > 1) Console.WriteLine($"[{name}]");
            foreach (var line in details) Console.WriteLine(line);
        }
    }

    private static IReadOnlyList<IAnalysisModule> SelectAnalysisModules(string? module)
    {
        if (module is null) return AnalysisModules.Production;
        var selected = AnalysisModules.Production
            .Where(candidate => string.Equals(candidate.Type, module, StringComparison.OrdinalIgnoreCase)
                || candidate.Type.EndsWith($".{module}", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (selected.Length == 0)
        {
            var names = string.Join("、", AnalysisModules.Production.Select(candidate => candidate.Type));
            throw new CliException($"找不到分析模組「{module}」。可用：{names}");
        }

        return selected;
    }

    /// <summary>
    ///   Uses TrayHost's existing bootstrap and readiness handshake before the
    ///   resident worker executes the start command.
    /// </summary>
    internal static async Task<int> StartAsync(StartRequest request, CancellationToken cancellationToken,
        Func<IReadOnlyList<string>, CancellationToken, Task<TrayHostLauncher.InvocationResult>>? invoke = null)
    {
        var arguments = request.OpenBrowser ? new[] { "start", "--browser" } : new[] { "start" };
        var result = await (invoke ?? TrayHostLauncher.InvokeAsync)(arguments, cancellationToken);
        if (result.Cancelled) return 1;
        if (result.Output.Length > 0) Console.WriteLine(result.Output);
        if (request.ObserveConsole)
            await ServiceLogObserver.RunAsync(LauncherSettings.Create(LauncherSettings.DefaultPort), cancellationToken);
        return 0;
    }

    /// <summary>
    ///   Hands an open request to the tray's worker, starting the tray first
    ///   when it is not running, so every way of opening a report runs under
    ///   the tray. The worker executes it with <see cref="OpenAsync"/>.
    /// </summary>
    internal static async Task<int> OpenThroughTrayAsync(OpenRequest request, CancellationToken cancellationToken,
        Func<IReadOnlyList<string>, CancellationToken, Task<TrayHostLauncher.InvocationResult>>? invoke = null)
    {
        var result = await (invoke ?? TrayHostLauncher.InvokeAsync)(BuildWorkerOpenArguments(request), cancellationToken);
        if (result.Cancelled) return 1;
        if (result.Output.Length > 0) Console.WriteLine(result.Output);
        return 0;
    }

    /// <summary>
    ///   Rebuilds the request for the worker. A folder is sent fully qualified
    ///   because the worker's working directory is not the caller's.
    /// </summary>
    internal static IReadOnlyList<string> BuildWorkerOpenArguments(OpenRequest request)
    {
        var arguments = new List<string> { "open" };
        if (request.ExpectedScope is not null) arguments.AddRange(["--scope", request.ExpectedScope]);
        else arguments.Add(Path.GetFullPath(request.Folder));
        if (request.Pin is not null) arguments.AddRange(["--pin", request.Pin]);
        if (!request.OpenBrowser) arguments.Add("--no-browser");
        return arguments;
    }

    /// <summary>
    ///   Loads and validates every registered scope without regenerating
    ///   analysis snapshots. An empty store is a valid result here;
    ///   only callers that cannot proceed without a scope reject it.
    /// </summary>
    internal static IReadOnlyList<ReportFolder> LoadRegisteredReports(ScopeStore store)
    {
        var registeredScopes = store.List();
        var reports = new List<ReportFolder>(registeredScopes.Count);
        foreach (var item in registeredScopes.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var expectedScope = ScopeId.Validate(item.Key);
            var report = ReportFolder.Load(item.Value);
            if (!string.Equals(expectedScope, report.Scope, StringComparison.Ordinal))
            {
                throw new CliException(
                    $"scope「{expectedScope}」與 {report.ReportPath} 的 scope_id「{report.Scope}」不一致。 ");
            }
            reports.Add(report);
        }

        return reports;
    }

    /// <summary>
    ///   Brings the service up and makes it serve exactly these reports:
    ///   registers each one, retires routes for scopes that are gone, and
    ///   publishes the path-free catalog. The launch mode is the caller's
    ///   because a console is right for a one-shot run and wrong for a worker.
    /// </summary>
    internal static async Task<LocalWebServiceClient> EnsureServiceAsync(
        LauncherSettings settings,
        IReadOnlyList<ReportFolder> reports,
        ServiceLaunchMode launchMode,
        CancellationToken cancellationToken)
    {
        ScopeCatalog.Write(settings.ScopeCatalogFile, reports);
        var service = await LocalWebServiceClient.EnsureAsync(
            settings,
            cancellationToken,
            launchMode);
        try
        {
            foreach (var report in reports)
            {
                await service.RegisterReportAsync(report, cancellationToken);
            }
            await service.RemoveUnregisteredReportRoutesAsync(
                reports.Select(report => report.Scope).ToHashSet(StringComparer.Ordinal),
                cancellationToken);
            await service.RegisterScopeCatalogAsync(settings.ScopeCatalogFile, cancellationToken);
            return service;
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }

    internal static async Task OpenAsync(OpenRequest request, CancellationToken cancellationToken)
    {
        var report = ReportFolder.Load(request.Folder);
        report.ValidatePin(request.Pin);
        if (request.ExpectedScope is not null
            && !string.Equals(request.ExpectedScope, report.Scope, StringComparison.Ordinal))
        {
            throw new CliException(
                $"scope「{request.ExpectedScope}」與 report.json 的 scope_id「{report.Scope}」不一致。 ");
        }
        if (TryAutoGenerate(request.Folder))
        {
            report = ReportFolder.Load(request.Folder);
        }

        var settings = LauncherSettings.Create(LauncherSettings.DefaultPort);
        using var service = await LocalWebServiceClient.EnsureAsync(settings, cancellationToken);
        await service.RegisterReportAsync(report, cancellationToken);
        var viewerUri = service.BuildViewerUri(report, request.Pin);

        Console.WriteLine($"TaskProgress Viewer：{viewerUri}");
        Console.WriteLine($"Scope：{report.Scope}");
        Console.WriteLine($"LocalWebService：PID {service.State.ProcessId}，port {settings.Port}");
        if (request.OpenBrowser)
        {
            Process.Start(new ProcessStartInfo(viewerUri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    /// <summary>
    ///   Refreshes every analysis module that has inputs in this folder, and
    ///   reports whether any produced something, which is what tells the
    ///   caller to reload the report. One module failing is isolated: it warns
    ///   and the rest still run, because a broken analyzer must not stop a
    ///   report being served.
    /// </summary>
    private static bool TryAutoGenerate(string folder)
    {
        var plan = PlanAnalysisModules(AnalysisModules.Production);
        var results = AnalysisRefresh.Run(folder, plan, false, message => Console.Error.WriteLine($"警告：{message}"));
        foreach (var result in results) Console.WriteLine(result.Summary);
        return results.Count > 0;
    }

    /// <summary>
    ///   Orders the modules by what they declare they read, and reports what
    ///   that left out. Diagnostics go to stderr: a cycle is a configuration
    ///   mistake, and an ignored dependency means the numbers that follow were
    ///   computed on less input than they claim to describe.
    /// </summary>
    private static ModuleDependencyPlan PlanAnalysisModules(
        IReadOnlyList<IAnalysisModule> modules)
    {
        var plan = ModuleDependencyGraph.Plan(modules);
        var names = modules.ToDictionary(
            module => module.Type,
            module => module.DisplayName,
            StringComparer.Ordinal);

        foreach (var cycle in plan.Cycles)
        {
            Console.Error.WriteLine(
                $"警告：分析模組相依成環，已停用環上全部模組：{cycle}");
        }

        foreach (var ignored in plan.IgnoredDependencies)
        {
            var reason = ignored.Reason == IgnoredDependencyReason.DisabledByCycle
                ? "因相依成環被停用"
                : "未註冊";
            var self = names.TryGetValue(ignored.ModuleType, out var name)
                ? name
                : ignored.ModuleType;
            Console.Error.WriteLine(
                $"警告：{self} 的相依模組「{ignored.DependsOnType}」{reason}，其數值未計入。");
        }

        return plan;
    }

    private static async Task<int> RunServiceCommandAsync(
        string[] args,
        CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            throw new CliException("用法：task-progress service status|stop [--port <port>]");
        }

        var action = args[0].ToLowerInvariant();
        var port = LauncherSettings.DefaultPort;
        for (var index = 1; index < args.Length; index++)
        {
            var value = args[index];
            if (!string.Equals(value, "--port", StringComparison.OrdinalIgnoreCase))
            {
                throw new CliException($"不支援的選項：{value}");
            }
            port = ParseInteger(ReadOptionValue(args, ref index, value), value, 1, 65535);
        }

        var settings = LauncherSettings.Create(port);
        using var service = await LocalWebServiceClient.TryConnectAsync(settings, cancellationToken);
        if (service is null)
        {
            Console.WriteLine($"LocalWebService 未在 {settings.BaseUri} 啟動。 ");
            return 0;
        }

        switch (action)
        {
            case "status":
                Console.WriteLine($"LocalWebService：{settings.BaseUri}");
                Console.WriteLine($"PID：{service.State.ProcessId}");
                Console.WriteLine($"Instance：{service.State.InstanceId}");
                Console.WriteLine($"Viewer root：{service.Status.WebRoot}");
                Console.WriteLine($"已註冊檔案：{service.Status.RegistrationCount}");
                return 0;
            case "stop":
                await service.ShutdownAsync(cancellationToken);
                Console.WriteLine("LocalWebService 已停止。 ");
                return 0;
            default:
                throw new CliException("用法：task-progress service status|stop [--port <port>]");
        }
    }

    private static string ReadOptionValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || args[index + 1].StartsWith('-'))
        {
            throw new CliException($"{option} 缺少值。 ");
        }
        return args[++index];
    }

    private static int ParseInteger(string value, string option, int minimum, int maximum)
    {
        if (!int.TryParse(value, out var result) || result < minimum || result > maximum)
        {
            throw new CliException($"{option} 必須是 {minimum} 到 {maximum} 的整數。 ");
        }
        return result;
    }

    private static bool IsHelp(string value) => value is "--help" or "-help" or "-h" or "help";

    internal static bool IsDirectChecklistActivation(string[] args) =>
        DocumentOpenRouter.IsDirectChecklistActivation(args);

    internal static bool IsDirectDocumentActivation(string[] args) =>
        DocumentOpenRouter.IsDirectActivation(args);

    private static void PrintHelp()
    {
        Console.WriteLine("TaskProgress Launcher");
        Console.WriteLine();
        Console.WriteLine("用法：");
        Console.WriteLine("  task-progress.exe <命令> [參數] [選項]");
        Console.WriteLine("  task-progress.exe <file.checklist|file.decisions> [--port <port>]");
        Console.WriteLine("  task-progress.exe <report-folder> [選項]");
        Console.WriteLine();
        Console.WriteLine("命令：");
        Console.WriteLine("  start                            啟動系統匣與服務；無參數亦同，預設不開瀏覽器");
        Console.WriteLine("  worker                           以 TrayHost owned worker 常駐（由 tray 啟動，非人工執行）");
        Console.WriteLine("  analyze <report-folder>          執行所有分析模組");
        Console.WriteLine("  analyze --module <名稱>          只執行指定模組，例如 time、cost");
        Console.WriteLine("  analyze --scope <scope-id>       分析已登記的 scope");
        Console.WriteLine("  report get <folder> [--task <id>] 取得 Report／任務及來源 revision，輸出 JSON");
        Console.WriteLine("  report validate <folder>        驗證 Report 與 developer overlay，輸出 JSON");
        Console.WriteLine("  report apply <folder> --input <file|-> [--dry-run]  提交操作；- 使用 UTF-8 stdin");
        Console.WriteLine("  report next <folder> --actor <tool> [--task <id>] [--session <名稱>] [--session-id <id>] [--dry-run]");
        Console.WriteLine("                                  把推算出的下一個子項寫成 Next；有效或執行中的 Next 不改寫");
        Console.WriteLine("    item.add 可帶 position；item.move 以 position.before／after 指定待處理子項目 ID");
        Console.WriteLine("    請求必須帶 actor（寫入工具，例如 codex），session（名稱）與 session_id 可省略；子項由他人執行中時以 claim: own／takeover 認領");
        Console.WriteLine("  report <動作> --scope <id>       以已登記 scope 取代 folder；exit code 0／2／3／4");
        Console.WriteLine("  checklist <task.checklist>       開啟 Checklist（服務路由可用時開網頁，否則開啟本機編輯器）");
        Console.WriteLine("  checklist validate <file>        僅驗證文件格式並輸出到 stdout，不開視窗");
        Console.WriteLine("  decisions <file.decisions>      開啟決策文件（服務路由可用時開網頁，否則開啟本機編輯器）");
        Console.WriteLine("  decisions validate <file>        驗證決策 JSON 與歷史，輸出 JSON");
        Console.WriteLine("  decisions request --file <file>  stdin 接收 load/confirm/reopen/revise，stdout 回 JSON；檢查 ok 欄位");
        Console.WriteLine("  decisions install|uninstall      管理目前使用者的 .decisions 檔案關聯");
        Console.WriteLine("  checklist request --file <file>  stdin 收一則 bridge JSON 訊息，處理後輸出到 stdout（由 LocalWebService 呼叫，非人工執行）");
        Console.WriteLine("  checklist install                註冊目前使用者的 .checklist 檔案關聯");
        Console.WriteLine("  checklist uninstall              移除 TaskProgress .checklist 檔案關聯");
        Console.WriteLine("  open <report-folder>             經系統匣開啟指定資料夾的報告；系統匣未啟動時先啟動");
        Console.WriteLine("  open --scope <scope-id>          經系統匣開啟已登記的 scope");
        Console.WriteLine("  show <report-folder>             登記缺少的 scope，經系統匣在瀏覽器開啟報告");
        Console.WriteLine("  show-scopes [folder]             開啟 Viewer 首頁，列出所有已載入的 scope");
        Console.WriteLine("  copy-url <report-folder>         複製本機報告網址，不登記 scope、不啟動服務或瀏覽器");
        Console.WriteLine("  scope add <report-folder>        以資料夾名稱自動產生並登記 scope");
        Console.WriteLine("  scope add <scope-id> <folder>    以指定名稱登記 scope");
        Console.WriteLine("  scope remove <scope-id>          移除 scope");
        Console.WriteLine("  scope list                       列出所有 scope");
        Console.WriteLine("  service status                   顯示 LocalWebService 狀態");
        Console.WriteLine("  service stop                     停止 LocalWebService");
        Console.WriteLine("  protocol install                 註冊 task-progress://");
        Console.WriteLine("  protocol uninstall               移除 task-progress://");
        Console.WriteLine();
        Console.WriteLine("選項：");
        Console.WriteLine("  --scope <scope-id>               使用已登記的 scope");
        Console.WriteLine("  --as-of <ISO timestamp>          固定分析時間，便於重現與測試");
        Console.WriteLine("  --module <名稱>                  選擇單一分析模組（time、cost）");
        Console.WriteLine("  --output <path>                  指定分析輸出，需搭配 --module");
        Console.WriteLine("  --port <port>                    service 與檔案開啟的連接埠，預設 8001；start／open 不接受");
        Console.WriteLine("  --no-browser                     不自動開啟瀏覽器");
        Console.WriteLine("  open --pin <task-id>             開啟並釘選卡片至最上方；重複呼叫不取消");
        Console.WriteLine("  start --browser                  啟動後開啟 Viewer");
        Console.WriteLine("  start --console                  持續觀察服務日誌；關閉觀察不停止服務");
        Console.WriteLine("  -h, -help, --help                顯示本說明");
        Console.WriteLine();
        Console.WriteLine("範例：");
        Console.WriteLine("  scope add \"W:\\UnityProject\\BonghuoVR\"");
        Console.WriteLine("  analyze --scope bonghuo-vr");
        Console.WriteLine("  checklist checklists\\task-a.checklist");
        Console.WriteLine("  checklist validate checklists\\task-a.checklist");
        Console.WriteLine("  start");
        Console.WriteLine("  open --scope bonghuo-vr --no-browser");
        Console.WriteLine("  http://127.0.0.1:8001/?scope=bonghuo-vr");
        Console.WriteLine();
        Console.WriteLine("資料夾名稱範例：BonghuoVR -> bonghuo-vr");
    }

    internal sealed record OpenRequest(
        string Folder,
        string? ExpectedScope,
        bool OpenBrowser,
        string? Pin = null);

    internal sealed record StartRequest(bool OpenBrowser, bool ObserveConsole = false);

    private sealed record AnalyzeRequest(
        string Folder,
        string? Output,
        string? Module,
        DateTimeOffset? AsOf);
}
