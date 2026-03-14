using Microsoft.EntityFrameworkCore;
using DomainForgeAgent.Core.Configuration;
using DomainForgeAgent.Core.Data;
using DomainForgeAgent.Core.Services;
using DomainForgeAgent.Api.Hubs;
using TaskStatus = DomainForgeAgent.Core.Models.TaskStatus;

var builder = WebApplication.CreateBuilder(args);

// Configuration
builder.Services.Configure<ForgeSettings>(builder.Configuration.GetSection("Forge"));

// Database
builder.Services.AddDbContext<ForgeDbContext>(options =>
{
    var dbPath = Path.Combine(
        builder.Configuration.GetValue<string>("Forge:WorkDirectory") ?? "/tmp/forge-workspaces",
        "forge.db");
    options.UseSqlite($"Data Source={dbPath}");
});

// Services
builder.Services.AddScoped<ITaskRepository, TaskRepository>();
builder.Services.AddScoped<IDevOpsScanner, DevOpsScanner>();
builder.Services.AddScoped<IForgeWorker, ForgeWorker>();

// SignalR for real-time updates
builder.Services.AddSignalR();

// CORS
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();

// Ensure database is created
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ForgeDbContext>();
    db.Database.EnsureCreated();
}

app.UseCors();

// API Endpoints
app.MapGet("/api/tasks", async (ITaskRepository repo, int? limit) =>
{
    var tasks = await repo.GetAllTasksAsync(limit ?? 100);
    return Results.Ok(tasks);
});

app.MapGet("/api/tasks/{id}", async (string id, ITaskRepository repo) =>
{
    var task = await repo.GetByIdAsync(id);
    return task != null ? Results.Ok(task) : Results.NotFound();
});

app.MapGet("/api/tasks/{id}/logs", async (string id, ITaskRepository repo, int? limit) =>
{
    var logs = await repo.GetLogsAsync(id, limit ?? 100);
    return Results.Ok(logs);
});

app.MapGet("/api/stats", async (ITaskRepository repo) =>
{
    var stats = await repo.GetStatsAsync();
    return Results.Ok(stats);
});

app.MapPost("/api/tasks/{id}/retry", async (string id, ITaskRepository repo, IForgeWorker worker) =>
{
    var task = await repo.GetByIdAsync(id);
    if (task == null) return Results.NotFound();
    
    task.Status = TaskStatus.Pending;
    task.ErrorMessage = null;
    await repo.UpdateAsync(task);
    
    _ = Task.Run(() => worker.ProcessTaskAsync(id));
    
    return Results.Ok(new { message = "Task queued for retry" });
});

app.MapPost("/api/scan", async (IDevOpsScanner scanner, IForgeWorker worker) =>
{
    var count = await scanner.ScanAsync();
    _ = Task.Run(() => worker.ProcessNextTaskAsync());
    return Results.Ok(new { newTasks = count });
});

// SignalR hub
app.MapHub<ForgeHub>("/hub");

// Serve static frontend
app.MapGet("/", () => Results.Content(GetIndexHtml(), "text/html"));

app.Run();

static string GetIndexHtml() => """
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>DomainForgeAgent Portal</title>
  <script src="https://cdnjs.cloudflare.com/ajax/libs/microsoft-signalr/8.0.0/signalr.min.js"></script>
  <style>
    :root {
      --bg: #0f0f0f;
      --card: #1a1a1a;
      --border: #333;
      --text: #e0e0e0;
      --text-dim: #888;
      --primary: #7c3aed;
      --success: #22c55e;
      --error: #ef4444;
      --warning: #f59e0b;
    }
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.5;
    }
    .container { max-width: 1400px; margin: 0 auto; padding: 20px; }
    header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 30px;
      padding-bottom: 20px;
      border-bottom: 1px solid var(--border);
    }
    h1 { font-size: 24px; display: flex; align-items: center; gap: 10px; }
    .status-dot {
      width: 10px;
      height: 10px;
      border-radius: 50%;
      background: var(--error);
    }
    .status-dot.connected { background: var(--success); animation: pulse 2s infinite; }
    @keyframes pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.5; } }
    .btn {
      background: var(--primary);
      color: white;
      border: none;
      padding: 8px 16px;
      border-radius: 6px;
      cursor: pointer;
      font-size: 14px;
    }
    .btn:hover { opacity: 0.9; }
    .stats {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
      gap: 15px;
      margin-bottom: 30px;
    }
    .stat-card {
      background: var(--card);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 20px;
      text-align: center;
    }
    .stat-value { font-size: 36px; font-weight: bold; margin-bottom: 5px; }
    .stat-label { color: var(--text-dim); font-size: 14px; }
    .stat-card.pending .stat-value { color: var(--warning); }
    .stat-card.running .stat-value { color: var(--primary); }
    .stat-card.completed .stat-value { color: var(--success); }
    .stat-card.failed .stat-value { color: var(--error); }
    .panel {
      background: var(--card);
      border: 1px solid var(--border);
      border-radius: 12px;
      margin-bottom: 20px;
    }
    .panel-header {
      padding: 15px 20px;
      border-bottom: 1px solid var(--border);
      font-weight: 600;
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .task-list { list-style: none; }
    .task-item {
      display: flex;
      align-items: center;
      gap: 15px;
      padding: 15px 20px;
      border-bottom: 1px solid var(--border);
      cursor: pointer;
      transition: background 0.2s;
    }
    .task-item:hover { background: rgba(255,255,255,0.03); }
    .task-item:last-child { border-bottom: none; }
    .task-status {
      width: 10px;
      height: 10px;
      border-radius: 50%;
      flex-shrink: 0;
    }
    .task-status.Pending { background: var(--warning); }
    .task-status.Running { background: var(--primary); animation: pulse 1s infinite; }
    .task-status.Completed { background: var(--success); }
    .task-status.Failed { background: var(--error); }
    .task-info { flex: 1; min-width: 0; }
    .task-title {
      font-weight: 500;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .task-meta { font-size: 13px; color: var(--text-dim); margin-top: 3px; }
    .task-time { color: var(--text-dim); font-size: 13px; }
    .logs {
      background: #111;
      border-radius: 8px;
      padding: 15px;
      max-height: 400px;
      overflow-y: auto;
      font-family: 'SF Mono', Monaco, Consolas, monospace;
      font-size: 13px;
      margin: 15px;
    }
    .log-entry { padding: 4px 0; }
    .log-entry.info { color: #60a5fa; }
    .log-entry.warn { color: #fbbf24; }
    .log-entry.error { color: #f87171; }
    .log-entry.debug { color: #888; }
    .log-time { color: #555; margin-right: 10px; }
    .empty { padding: 40px; text-align: center; color: var(--text-dim); }
    .modal {
      display: none;
      position: fixed;
      inset: 0;
      background: rgba(0,0,0,0.8);
      align-items: center;
      justify-content: center;
      z-index: 1000;
    }
    .modal.active { display: flex; }
    .modal-content {
      background: var(--card);
      border: 1px solid var(--border);
      border-radius: 16px;
      width: 90%;
      max-width: 800px;
      max-height: 80vh;
      overflow: auto;
    }
    .modal-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 20px;
      border-bottom: 1px solid var(--border);
    }
    .modal-close {
      background: none;
      border: none;
      color: var(--text);
      font-size: 24px;
      cursor: pointer;
    }
    a { color: var(--primary); }
  </style>
</head>
<body>
  <div class="container">
    <header>
      <h1>
        <span class="status-dot" id="status-dot"></span>
        DomainForgeAgent
      </h1>
      <button class="btn" onclick="triggerScan()">🔍 Scan Now</button>
    </header>
    
    <div class="stats" id="stats">
      <div class="stat-card">
        <div class="stat-value" id="stat-total">-</div>
        <div class="stat-label">Total Tasks</div>
      </div>
      <div class="stat-card pending">
        <div class="stat-value" id="stat-pending">-</div>
        <div class="stat-label">Pending</div>
      </div>
      <div class="stat-card running">
        <div class="stat-value" id="stat-running">-</div>
        <div class="stat-label">Running</div>
      </div>
      <div class="stat-card completed">
        <div class="stat-value" id="stat-completed">-</div>
        <div class="stat-label">Completed</div>
      </div>
      <div class="stat-card failed">
        <div class="stat-value" id="stat-failed">-</div>
        <div class="stat-label">Failed</div>
      </div>
    </div>
    
    <div class="panel">
      <div class="panel-header">Recent Tasks</div>
      <div class="panel-content">
        <ul class="task-list" id="task-list">
          <li class="empty">Loading tasks...</li>
        </ul>
      </div>
    </div>
    
    <div class="panel">
      <div class="panel-header">Live Logs</div>
      <div class="logs" id="live-logs">
        <div class="log-entry info">Waiting for activity...</div>
      </div>
    </div>
  </div>
  
  <div class="modal" id="task-modal">
    <div class="modal-content">
      <div class="modal-header">
        <h2 id="modal-title">Task Details</h2>
        <button class="modal-close" onclick="closeModal()">&times;</button>
      </div>
      <div id="modal-body"></div>
    </div>
  </div>
  
  <script>
    const connection = new signalR.HubConnectionBuilder()
      .withUrl("/hub")
      .withAutomaticReconnect()
      .build();
    
    const statusDot = document.getElementById('status-dot');
    const liveLogs = document.getElementById('live-logs');
    
    connection.onreconnecting(() => statusDot.classList.remove('connected'));
    connection.onreconnected(() => { statusDot.classList.add('connected'); loadData(); });
    connection.onclose(() => statusDot.classList.remove('connected'));
    
    connection.on("TaskUpdated", () => loadData());
    connection.on("LogAdded", (taskId, level, message) => {
      addLogEntry(level, message);
      loadData();
    });
    
    connection.start()
      .then(() => { statusDot.classList.add('connected'); loadData(); })
      .catch(err => console.error(err));
    
    function addLogEntry(level, message) {
      const time = new Date().toLocaleTimeString();
      const entry = document.createElement('div');
      entry.className = `log-entry ${level}`;
      entry.innerHTML = `<span class="log-time">${time}</span>${escapeHtml(message)}`;
      liveLogs.appendChild(entry);
      liveLogs.scrollTop = liveLogs.scrollHeight;
      while (liveLogs.children.length > 100) liveLogs.removeChild(liveLogs.firstChild);
    }
    
    function escapeHtml(text) {
      const div = document.createElement('div');
      div.textContent = text;
      return div.innerHTML;
    }
    
    async function loadData() {
      await Promise.all([loadStats(), loadTasks()]);
    }
    
    async function loadStats() {
      const stats = await fetch('/api/stats').then(r => r.json());
      document.getElementById('stat-total').textContent = stats.total;
      document.getElementById('stat-pending').textContent = stats.pending;
      document.getElementById('stat-running').textContent = stats.running;
      document.getElementById('stat-completed').textContent = stats.completed;
      document.getElementById('stat-failed').textContent = stats.failed;
    }
    
    async function loadTasks() {
      const tasks = await fetch('/api/tasks?limit=20').then(r => r.json());
      const list = document.getElementById('task-list');
      
      if (!tasks.length) {
        list.innerHTML = '<li class="empty">No tasks yet</li>';
        return;
      }
      
      list.innerHTML = tasks.map(task => `
        <li class="task-item" onclick="showTask('${task.id}')">
          <div class="task-status ${task.status}"></div>
          <div class="task-info">
            <div class="task-title">${escapeHtml(task.title)}</div>
            <div class="task-meta">DevOps #${task.devOpsId} · ${task.status}</div>
          </div>
          <div class="task-time">${formatTime(task.updatedAt)}</div>
        </li>
      `).join('');
    }
    
    function formatTime(dateStr) {
      if (!dateStr) return '-';
      const date = new Date(dateStr);
      const now = new Date();
      const diff = (now - date) / 1000;
      if (diff < 60) return 'Just now';
      if (diff < 3600) return Math.floor(diff / 60) + 'm ago';
      if (diff < 86400) return Math.floor(diff / 3600) + 'h ago';
      return date.toLocaleDateString();
    }
    
    async function showTask(id) {
      const [task, logs] = await Promise.all([
        fetch(`/api/tasks/${id}`).then(r => r.json()),
        fetch(`/api/tasks/${id}/logs`).then(r => r.json())
      ]);
      
      document.getElementById('modal-title').textContent = task.title;
      document.getElementById('modal-body').innerHTML = `
        <div style="padding: 20px">
          <p><strong>Status:</strong> ${task.status}</p>
          <p><strong>DevOps ID:</strong> #${task.devOpsId}</p>
          <p><strong>Repository:</strong> ${escapeHtml(task.repoUrl)}</p>
          ${task.branchName ? `<p><strong>Branch:</strong> ${task.branchName}</p>` : ''}
          ${task.prUrl ? `<p><strong>PR:</strong> <a href="${task.prUrl}" target="_blank">${task.prUrl}</a></p>` : ''}
          ${task.errorMessage ? `<p><strong>Error:</strong> <span style="color:#f87171">${escapeHtml(task.errorMessage)}</span></p>` : ''}
          ${task.status === 'Failed' ? `<p><button class="btn" onclick="retryTask('${id}')">🔄 Retry</button></p>` : ''}
          <h3 style="margin-top:20px">Logs</h3>
          <div class="logs" style="max-height:300px">
            ${logs.reverse().map(log => `
              <div class="log-entry ${log.level}">
                <span class="log-time">${new Date(log.createdAt).toLocaleTimeString()}</span>
                ${escapeHtml(log.message)}
              </div>
            `).join('')}
          </div>
        </div>
      `;
      document.getElementById('task-modal').classList.add('active');
    }
    
    function closeModal() {
      document.getElementById('task-modal').classList.remove('active');
    }
    
    async function triggerScan() {
      addLogEntry('info', 'Triggering manual scan...');
      const result = await fetch('/api/scan', { method: 'POST' }).then(r => r.json());
      addLogEntry('info', `Scan complete. New tasks: ${result.newTasks}`);
      loadData();
    }
    
    async function retryTask(id) {
      await fetch(`/api/tasks/${id}/retry`, { method: 'POST' });
      closeModal();
      loadData();
    }
    
    document.getElementById('task-modal').addEventListener('click', (e) => {
      if (e.target.id === 'task-modal') closeModal();
    });
    
    setInterval(loadData, 30000);
  </script>
</body>
</html>
""";
