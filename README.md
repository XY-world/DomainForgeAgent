# DomainForgeAgent

🤖 AI-powered development agent that automatically processes Azure DevOps tasks using Claude Code CLI.

## Architecture

```
┌─────────────────────────────────────────────────────────────┐
│                    DomainForgeAgent                          │
├─────────────────────────────────────────────────────────────┤
│  ┌─────────────┐                                            │
│  │   Worker    │ ─── Cron Schedule (*/5 * * * *)           │
│  │  Service    │                                            │
│  └──────┬──────┘                                            │
│         │                                                    │
│  ┌──────▼──────┐    ┌──────────┐    ┌─────────────┐        │
│  │  DevOps     │───▶│  SQLite  │◀───│   Portal    │        │
│  │  Scanner    │    │    DB    │    │   (API)     │        │
│  └──────┬──────┘    └──────────┘    └─────────────┘        │
│         │                                                    │
│  ┌──────▼──────────────────────────────────────────────┐   │
│  │                    Forge Worker                      │   │
│  │  1. git clone → 2. create branch                    │   │
│  │  3. read .claude/PROMPT.md → 4. claude --print      │   │
│  │  5. dotnet test → 6. commit → 7. create PR          │   │
│  └─────────────────────────────────────────────────────┘   │
└─────────────────────────────────────────────────────────────┘
```

## Projects

| Project | Description |
|---------|-------------|
| `DomainForgeAgent.Core` | Core domain models, services, and data access |
| `DomainForgeAgent.Worker` | Background service for cron-based scanning |
| `DomainForgeAgent.Api` | Web API + Portal for monitoring |

## Prerequisites

- .NET 8 SDK
- Claude Code CLI (`claude`) installed and authenticated
- Git configured with Azure DevOps credentials
- Azure DevOps PAT with:
  - Work Items (Read/Write)
  - Code (Read/Write)

## Setup

### 1. Clone and Build

```bash
cd DomainForgeAgent
dotnet restore
dotnet build
```

### 2. Configure

Edit `src/Api/appsettings.json` and `src/Worker/appsettings.json`:

```json
{
  "Forge": {
    "WorkDirectory": "/tmp/forge-workspaces",
    "ClaudeCodePath": "claude",
    "ScanCron": "*/5 * * * *",
    "DevOps": {
      "Organization": "your-organization",
      "Project": "your-project",
      "PersonalAccessToken": "your-pat",
      "TaskTag": "forge-ready"
    }
  }
}
```

Or use environment variables:
```bash
export Forge__DevOps__Organization=your-org
export Forge__DevOps__Project=your-project
export Forge__DevOps__PersonalAccessToken=your-pat
```

### 3. Run

**Portal only (API + Web UI):**
```bash
dotnet run --project src/Api
# Open http://localhost:5000
```

**Worker only (background scanning):**
```bash
dotnet run --project src/Worker
```

**Both (production):**
```bash
# Terminal 1
dotnet run --project src/Api

# Terminal 2
dotnet run --project src/Worker
```

## Creating Tasks in Azure DevOps

Create a work item (Task, User Story, Bug) with:

1. **Tag**: `forge-ready` (or your configured tag)
2. **Description** with forge config:

```markdown
```forge-config
repo: https://dev.azure.com/org/project/_git/my-repo
template: .claude/templates/feature.md
requirements: |
  Implement a new user authentication feature:
  - Add login endpoint
  - Add JWT token generation
  - Write unit tests
```　
```

## Repository Setup

In your target repository, create `.claude/PROMPT.md`:

```markdown
# Implementation Task

## Requirements
{{REQUIREMENTS}}

## Instructions
1. Analyze the existing codebase structure
2. Implement the requirements following project conventions
3. Write comprehensive unit tests
4. Ensure all tests pass before completion

## Constraints
- Follow existing code style
- Add appropriate error handling
- Include inline documentation
```

## API Endpoints

| Endpoint | Method | Description |
|----------|--------|-------------|
| `/api/tasks` | GET | List all tasks |
| `/api/tasks/{id}` | GET | Get task details |
| `/api/tasks/{id}/logs` | GET | Get task logs |
| `/api/tasks/{id}/retry` | POST | Retry failed task |
| `/api/stats` | GET | Get statistics |
| `/api/scan` | POST | Trigger manual scan |

## SignalR Hub

Connect to `/hub` for real-time updates:

- `TaskUpdated(taskId, status)` - Task status changed
- `LogAdded(taskId, level, message)` - New log entry

## Task Workflow

1. **Scan** - Query DevOps for work items with `forge-ready` tag
2. **Parse** - Extract `forge-config` block from description
3. **Clone** - Clone or pull the repository
4. **Branch** - Create `forge/{devops-id}-{timestamp}` branch
5. **Prompt** - Read `.claude/PROMPT.md` and inject requirements
6. **Execute** - Run `claude --print` with the prompt
7. **Test** - Run `dotnet test` (or npm test, pytest, etc.)
8. **Commit** - Stage, commit, and push changes
9. **PR** - Create pull request via DevOps API
10. **Comment** - Add PR link as comment on work item

## Deployment

### Docker

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Api -c Release -o /app/api
RUN dotnet publish src/Worker -c Release -o /app/worker

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/api ./api
COPY --from=build /app/worker ./worker
# Install Claude Code CLI here
```

### Systemd

```ini
[Unit]
Description=DomainForgeAgent Worker

[Service]
WorkingDirectory=/opt/domain-forge-agent
ExecStart=/usr/bin/dotnet src/Worker/bin/Release/net8.0/DomainForgeAgent.Worker.dll
Restart=always

[Install]
WantedBy=multi-user.target
```

## License

MIT
