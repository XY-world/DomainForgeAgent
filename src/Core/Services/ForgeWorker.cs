using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using LibGit2Sharp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DomainForgeAgent.Core.Configuration;
using DomainForgeAgent.Core.Models;
using TaskStatus = DomainForgeAgent.Core.Models.TaskStatus;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DomainForgeAgent.Core.Services;

public interface IForgeWorker
{
    Task<ForgeResult> ProcessTaskAsync(string taskId);
    Task ProcessNextTaskAsync();
    bool IsRunning { get; }
    ForgeTask? CurrentTask { get; }
}

public class ForgeResult
{
    public bool Success { get; set; }
    public string? PrUrl { get; set; }
    public string? Error { get; set; }
}

public class ForgeWorker : IForgeWorker
{
    private readonly ForgeSettings _settings;
    private readonly ITaskRepository _repository;
    private readonly IDevOpsScanner _scanner;
    private readonly ILogger<ForgeWorker> _logger;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public bool IsRunning { get; private set; }
    public ForgeTask? CurrentTask { get; private set; }

    public event EventHandler<ForgeTask>? TaskStarted;
    public event EventHandler<(ForgeTask Task, string PrUrl)>? TaskCompleted;
    public event EventHandler<(ForgeTask Task, Exception Error)>? TaskFailed;
    public event EventHandler<(string TaskId, string Level, string Message)>? LogAdded;

    public ForgeWorker(
        IOptions<ForgeSettings> settings,
        ITaskRepository repository,
        IDevOpsScanner scanner,
        ILogger<ForgeWorker> logger)
    {
        _settings = settings.Value;
        _repository = repository;
        _scanner = scanner;
        _logger = logger;

        Directory.CreateDirectory(_settings.WorkDirectory);
    }

    public async Task ProcessNextTaskAsync()
    {
        if (IsRunning)
        {
            _logger.LogWarning("Worker is already processing a task");
            return;
        }

        var tasks = await _repository.GetPendingTasksAsync();
        if (!tasks.Any())
        {
            _logger.LogDebug("No pending tasks");
            return;
        }

        await ProcessTaskAsync(tasks.First().Id);
    }

    public async Task<ForgeResult> ProcessTaskAsync(string taskId)
    {
        await _semaphore.WaitAsync();
        try
        {
            var task = await _repository.GetByIdAsync(taskId);
            if (task == null)
            {
                return new ForgeResult { Success = false, Error = "Task not found" };
            }

            IsRunning = true;
            CurrentTask = task;
            TaskStarted?.Invoke(this, task);

            try
            {
                await Log(taskId, "info", "Starting task processing");
                task.Status = TaskStatus.Running;
                task.StartedAt = DateTime.UtcNow;
                await _repository.UpdateAsync(task);

                // Step 1: Clone/Pull repository
                var repoDir = await SetupRepositoryAsync(task);

                // Step 2: Create feature branch
                var branchName = await CreateBranchAsync(task, repoDir);
                task.BranchName = branchName;
                await _repository.UpdateAsync(task);

                // Step 3: Read prompt template and prepare
                var prompt = await PreparePromptAsync(task, repoDir);

                // Step 4: Execute Claude Code
                await ExecuteClaudeCodeAsync(task, repoDir, prompt);

                // Step 5: Run tests
                await RunTestsAsync(repoDir);

                // Step 6: Commit and push
                await CommitAndPushAsync(task, repoDir, branchName);

                // Step 7: Create PR
                var prUrl = await CreatePullRequestAsync(task, branchName);
                task.PrUrl = prUrl;

                // Step 8: Comment on DevOps work item
                await CommentOnDevOpsAsync(task, prUrl);

                // Success!
                task.Status = TaskStatus.Completed;
                task.CompletedAt = DateTime.UtcNow;
                await _repository.UpdateAsync(task);

                await Log(taskId, "info", "Task completed successfully", prUrl);
                TaskCompleted?.Invoke(this, (task, prUrl));

                return new ForgeResult { Success = true, PrUrl = prUrl };
            }
            catch (Exception ex)
            {
                await Log(taskId, "error", $"Task failed: {ex.Message}", ex.StackTrace);
                task.Status = TaskStatus.Failed;
                task.ErrorMessage = ex.Message;
                task.CompletedAt = DateTime.UtcNow;
                await _repository.UpdateAsync(task);

                TaskFailed?.Invoke(this, (task, ex));
                return new ForgeResult { Success = false, Error = ex.Message };
            }
            finally
            {
                IsRunning = false;
                CurrentTask = null;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private async Task<string> SetupRepositoryAsync(ForgeTask task)
    {
        var repoName = ExtractRepoName(task.RepoUrl);
        var repoDir = Path.Combine(_settings.WorkDirectory, repoName);

        await Log(task.Id, "info", $"Setting up repository: {repoName}");

        if (Directory.Exists(repoDir))
        {
            await Log(task.Id, "info", "Repository exists, pulling latest changes");
            using var repo = new Repository(repoDir);
            var signature = new Signature("DomainForgeAgent", "forge@example.com", DateTimeOffset.Now);
            Commands.Pull(repo, signature, new PullOptions());
        }
        else
        {
            await Log(task.Id, "info", "Cloning repository");
            Repository.Clone(task.RepoUrl, repoDir);
        }

        return repoDir;
    }

    private async Task<string> CreateBranchAsync(ForgeTask task, string repoDir)
    {
        var branchName = $"forge/{task.DevOpsId}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        await Log(task.Id, "info", $"Creating branch: {branchName}");

        using var repo = new Repository(repoDir);
        var branch = repo.CreateBranch(branchName);
        Commands.Checkout(repo, branch);

        return branchName;
    }

    private async Task<string> PreparePromptAsync(ForgeTask task, string repoDir)
    {
        var templatePath = Path.Combine(repoDir, task.TemplatePath);
        await Log(task.Id, "info", $"Reading prompt template: {task.TemplatePath}");

        string template;
        if (File.Exists(templatePath))
        {
            template = await File.ReadAllTextAsync(templatePath);
        }
        else
        {
            await Log(task.Id, "warn", "Template not found, using default prompt structure");
            template = """
                # Task Implementation

                Please implement the following requirements:

                {{REQUIREMENTS}}

                ## Instructions
                1. Analyze the codebase structure
                2. Implement the required changes
                3. Write appropriate unit tests
                4. Ensure all tests pass
                """;
        }

        return template
            .Replace("{{REQUIREMENTS}}", task.Description ?? "")
            .Replace("{{TITLE}}", task.Title)
            .Replace("{{DEVOPS_ID}}", task.DevOpsId.ToString());
    }

    private async Task ExecuteClaudeCodeAsync(ForgeTask task, string repoDir, string prompt)
    {
        await Log(task.Id, "info", "Executing Claude Code CLI");

        var promptFile = Path.Combine(repoDir, ".forge-prompt.md");
        await File.WriteAllTextAsync(promptFile, prompt);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _settings.ClaudeCodePath,
                Arguments = $"--print --dangerously-skip-permissions \"{prompt.Substring(0, Math.Min(1000, prompt.Length))}...\"",
                WorkingDirectory = repoDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            using var process = Process.Start(psi) ?? throw new Exception("Failed to start Claude Code");

            var output = new StringBuilder();
            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null)
                {
                    output.AppendLine(e.Data);
                    _logger.LogDebug("Claude: {Output}", e.Data);
                }
            };
            process.BeginOutputReadLine();

            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            if (process.ExitCode != 0)
            {
                throw new Exception($"Claude Code failed with code {process.ExitCode}: {error}");
            }

            await Log(task.Id, "info", "Claude Code execution completed");
        }
        finally
        {
            if (File.Exists(promptFile))
                File.Delete(promptFile);
        }
    }

    private async Task RunTestsAsync(string repoDir)
    {
        await Log(CurrentTask!.Id, "info", "Running tests");

        // Try .NET first
        var csprojFiles = Directory.GetFiles(repoDir, "*.csproj", SearchOption.AllDirectories);
        if (csprojFiles.Any())
        {
            await RunCommandAsync("dotnet", "test", repoDir);
            return;
        }

        // Try npm
        var packageJson = Path.Combine(repoDir, "package.json");
        if (File.Exists(packageJson))
        {
            await RunCommandAsync("npm", "test", repoDir);
            return;
        }

        await Log(CurrentTask.Id, "warn", "No test framework detected, skipping tests");
    }

    private async Task CommitAndPushAsync(ForgeTask task, string repoDir, string branchName)
    {
        await Log(task.Id, "info", "Committing and pushing changes");

        using var repo = new Repository(repoDir);

        // Stage all changes
        Commands.Stage(repo, "*");

        var status = repo.RetrieveStatus();
        if (!status.IsDirty)
        {
            throw new Exception("No changes to commit");
        }

        // Commit
        var signature = new Signature("DomainForgeAgent", "forge@example.com", DateTimeOffset.Now);
        var commitMessage = $"feat: {task.Title}\n\nImplemented by DomainForgeAgent\nDevOps: #{task.DevOpsId}";
        repo.Commit(commitMessage, signature, signature);

        // Push
        var remote = repo.Network.Remotes["origin"];
        var options = new PushOptions
        {
            CredentialsProvider = (_, _, _) => new UsernamePasswordCredentials
            {
                Username = "x-oauth-basic",
                Password = _settings.DevOps.PersonalAccessToken
            }
        };
        repo.Network.Push(remote, $"refs/heads/{branchName}", options);

        await Log(task.Id, "info", $"Pushed changes to {branchName}");
    }

    private async Task<string> CreatePullRequestAsync(ForgeTask task, string branchName)
    {
        await Log(task.Id, "info", "Creating pull request");

        var repoName = ExtractRepoName(task.RepoUrl);
        var baseUrl = task.RepoUrl.Replace($"/_git/{repoName}", "/_apis/git/repositories");

        using var httpClient = new HttpClient();
        var authValue = Convert.ToBase64String(Encoding.ASCII.GetBytes($":{_settings.DevOps.PersonalAccessToken}"));
        httpClient.DefaultRequestHeaders.Add("Authorization", $"Basic {authValue}");

        var prRequest = new
        {
            sourceRefName = $"refs/heads/{branchName}",
            targetRefName = "refs/heads/main",
            title = $"[Forge] {task.Title}",
            description = $"## Auto-generated PR by DomainForgeAgent\n\n**DevOps Work Item:** #{task.DevOpsId}\n\n### Changes\n{task.Description}"
        };

        var response = await httpClient.PostAsJsonAsync(
            $"{baseUrl}/{repoName}/pullrequests?api-version=7.0",
            prRequest);

        if (!response.IsSuccessStatusCode)
        {
            // Try master branch
            prRequest = prRequest with { targetRefName = "refs/heads/master" };
            response = await httpClient.PostAsJsonAsync(
                $"{baseUrl}/{repoName}/pullrequests?api-version=7.0",
                prRequest);
        }

        response.EnsureSuccessStatusCode();

        var pr = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var prId = pr?["pullRequestId"]?.ToString() ?? "unknown";
        var prUrl = $"https://dev.azure.com/{_settings.DevOps.Organization}/{_settings.DevOps.Project}/_git/{repoName}/pullrequest/{prId}";

        await Log(task.Id, "info", $"Created PR: {prId}");
        return prUrl;
    }

    private async Task CommentOnDevOpsAsync(ForgeTask task, string prUrl)
    {
        await Log(task.Id, "info", "Adding comment to DevOps work item");

        var comment = $"""
            ## 🤖 DomainForgeAgent - Implementation Complete

            **Pull Request:** {prUrl}

            The implementation has been completed and a PR has been created. Please review the changes.

            ---
            *Automated by DomainForgeAgent*
            """;

        await _scanner.AddCommentAsync(task.DevOpsId, comment);
    }

    private async Task RunCommandAsync(string command, string args, string workingDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = command,
            Arguments = args,
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        using var process = Process.Start(psi) ?? throw new Exception($"Failed to start {command}");
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            var error = await process.StandardError.ReadToEndAsync();
            throw new Exception($"{command} failed: {error}");
        }
    }

    private string ExtractRepoName(string url)
    {
        var match = Regex.Match(url, @"/_git/([^/\?]+)");
        return match.Success ? match.Groups[1].Value : "repo";
    }

    private async Task Log(string taskId, string level, string message, string? details = null)
    {
        _logger.Log(
            level switch
            {
                "error" => LogLevel.Error,
                "warn" => LogLevel.Warning,
                "debug" => LogLevel.Debug,
                _ => LogLevel.Information
            },
            "[{TaskId}] {Message}", taskId, message);

        await _repository.AddLogAsync(taskId, level, message, details);
        LogAdded?.Invoke(this, (taskId, level, message));
    }
}
