namespace DomainForgeAgent.Core.Configuration;

public class DevOpsSettings
{
    public string Organization { get; set; } = string.Empty;
    public string Project { get; set; } = string.Empty;
    public string PersonalAccessToken { get; set; } = string.Empty;
    public string TaskTag { get; set; } = "forge-ready";
}

public class ForgeSettings
{
    public string WorkDirectory { get; set; } = "/tmp/forge-workspaces";
    public string ClaudeCodePath { get; set; } = "claude";
    public string ScanCron { get; set; } = "*/5 * * * *";
    public int PortalPort { get; set; } = 3010;
    public DevOpsSettings DevOps { get; set; } = new();
}
