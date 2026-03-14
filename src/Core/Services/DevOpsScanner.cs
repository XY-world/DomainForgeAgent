using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using DomainForgeAgent.Core.Configuration;
using DomainForgeAgent.Core.Models;

namespace DomainForgeAgent.Core.Services;

public interface IDevOpsScanner
{
    Task<int> ScanAsync();
    Task AddCommentAsync(int workItemId, string comment);
    Task UpdateWorkItemStateAsync(int workItemId, string state);
}

public class DevOpsScanner : IDevOpsScanner
{
    private readonly DevOpsSettings _settings;
    private readonly ITaskRepository _repository;
    private readonly ILogger<DevOpsScanner> _logger;
    private readonly VssConnection _connection;
    private readonly WorkItemTrackingHttpClient _witClient;

    public DevOpsScanner(
        IOptions<ForgeSettings> settings,
        ITaskRepository repository,
        ILogger<DevOpsScanner> logger)
    {
        _settings = settings.Value.DevOps;
        _repository = repository;
        _logger = logger;

        var credentials = new VssBasicCredential(string.Empty, _settings.PersonalAccessToken);
        var uri = new Uri($"https://dev.azure.com/{_settings.Organization}");
        _connection = new VssConnection(uri, credentials);
        _witClient = _connection.GetClient<WorkItemTrackingHttpClient>();
    }

    public async Task<int> ScanAsync()
    {
        _logger.LogInformation("Scanning for tasks with tag: {Tag}", _settings.TaskTag);

        try
        {
            var workItems = await QueryWorkItemsAsync();
            _logger.LogInformation("Found {Count} work items", workItems.Count);

            int newTasks = 0;
            foreach (var item in workItems)
            {
                if (await ProcessWorkItemAsync(item))
                    newTasks++;
            }

            _logger.LogInformation("Created {Count} new tasks", newTasks);
            return newTasks;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error scanning DevOps");
            throw;
        }
    }

    private async Task<List<WorkItem>> QueryWorkItemsAsync()
    {
        var wiql = new Wiql
        {
            Query = $@"
                SELECT [System.Id], [System.Title], [System.Description], [System.Tags]
                FROM WorkItems
                WHERE [System.TeamProject] = '{_settings.Project}'
                  AND [System.Tags] CONTAINS '{_settings.TaskTag}'
                  AND [System.State] NOT IN ('Done', 'Closed', 'Resolved')
                ORDER BY [System.CreatedDate] ASC"
        };

        var result = await _witClient.QueryByWiqlAsync(wiql, _settings.Project);

        if (result.WorkItems == null || !result.WorkItems.Any())
            return new List<WorkItem>();

        var ids = result.WorkItems.Select(wi => wi.Id).ToArray();
        var workItems = await _witClient.GetWorkItemsAsync(ids, expand: WorkItemExpand.All);

        return workItems.ToList();
    }

    private async Task<bool> ProcessWorkItemAsync(WorkItem workItem)
    {
        var devOpsId = workItem.Id ?? 0;

        if (await _repository.ExistsByDevOpsIdAsync(devOpsId))
        {
            _logger.LogDebug("Task {DevOpsId} already exists, skipping", devOpsId);
            return false;
        }

        var description = workItem.Fields.GetValueOrDefault("System.Description")?.ToString() ?? "";
        var config = ParseForgeConfig(description);

        if (string.IsNullOrEmpty(config.Repo))
        {
            _logger.LogWarning("Task {DevOpsId} missing repo URL, skipping", devOpsId);
            return false;
        }

        var task = new ForgeTask
        {
            DevOpsId = devOpsId,
            DevOpsUrl = $"https://dev.azure.com/{_settings.Organization}/{_settings.Project}/_workitems/edit/{devOpsId}",
            Title = workItem.Fields.GetValueOrDefault("System.Title")?.ToString() ?? "Untitled",
            Description = config.Requirements ?? description,
            RepoUrl = config.Repo,
            TemplatePath = config.Template ?? ".claude/PROMPT.md",
            Status = Models.TaskStatus.Pending
        };

        await _repository.CreateAsync(task);
        await _repository.AddLogAsync(task.Id, "info", "Task created from DevOps work item", 
            System.Text.Json.JsonSerializer.Serialize(new { devOpsId, task.Title }));

        _logger.LogInformation("Created task {TaskId} from DevOps {DevOpsId}: {Title}", task.Id, devOpsId, task.Title);
        return true;
    }

    private ForgeConfig ParseForgeConfig(string description)
    {
        var config = new ForgeConfig();

        // Try to extract forge-config block
        var configMatch = Regex.Match(description, @"```forge-config\n([\s\S]*?)```");
        if (configMatch.Success)
        {
            var configText = configMatch.Groups[1].Value;

            var repoMatch = Regex.Match(configText, @"repo:\s*(.+)");
            var templateMatch = Regex.Match(configText, @"template:\s*(.+)");
            var reqMatch = Regex.Match(configText, @"requirements:\s*\|\n([\s\S]*?)(?=\n\w|$)");

            if (repoMatch.Success) config.Repo = repoMatch.Groups[1].Value.Trim();
            if (templateMatch.Success) config.Template = templateMatch.Groups[1].Value.Trim();
            if (reqMatch.Success) config.Requirements = reqMatch.Groups[1].Value.Trim();
        }

        // Fallback: try to find repo URL anywhere in description
        if (string.IsNullOrEmpty(config.Repo))
        {
            var urlMatch = Regex.Match(description, @"https://dev\.azure\.com/[^\s<>""]+/_git/[^\s<>""]+");
            if (urlMatch.Success) config.Repo = urlMatch.Value;
        }

        return config;
    }

    public async Task AddCommentAsync(int workItemId, string comment)
    {
        try
        {
            var commentCreate = new CommentCreate { Text = comment };
            await _witClient.AddCommentAsync(commentCreate, _settings.Project, workItemId);
            _logger.LogInformation("Added comment to work item {WorkItemId}", workItemId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add comment to work item {WorkItemId}", workItemId);
        }
    }

    public async Task UpdateWorkItemStateAsync(int workItemId, string state)
    {
        try
        {
            var patchDocument = new Microsoft.VisualStudio.Services.WebApi.Patch.Json.JsonPatchDocument
            {
                new() { Operation = Microsoft.VisualStudio.Services.WebApi.Patch.Operation.Add, Path = "/fields/System.State", Value = state }
            };
            await _witClient.UpdateWorkItemAsync(patchDocument, workItemId);
            _logger.LogInformation("Updated work item {WorkItemId} state to {State}", workItemId, state);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update work item {WorkItemId} state", workItemId);
        }
    }
}
