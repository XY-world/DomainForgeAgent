using Microsoft.EntityFrameworkCore;
using DomainForgeAgent.Core.Configuration;
using DomainForgeAgent.Core.Data;
using DomainForgeAgent.Core.Services;
using DomainForgeAgent.Worker;

var builder = Host.CreateApplicationBuilder(args);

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

// Background worker
builder.Services.AddHostedService<ScannerWorker>();

var host = builder.Build();

// Ensure database is created
using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ForgeDbContext>();
    db.Database.EnsureCreated();
}

Console.WriteLine("=".PadRight(50, '='));
Console.WriteLine("  DomainForgeAgent Worker Starting...");
Console.WriteLine("=".PadRight(50, '='));

host.Run();
