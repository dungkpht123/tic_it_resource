using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);

Host.CreateDefaultBuilder(args)
    .UseContentRoot(AppContext.BaseDirectory)
    .UseWindowsService(options => options.ServiceName = "TIC IT Resource Agent")
    .ConfigureServices((context, services) => {
        services.AddSingleton<AppTrafficMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<AppTrafficMonitor>());
        services.AddHostedService<Worker>();
        services.AddHostedService<DownloadMonitor>();
        services.AddHostedService<FileGateService>();
        services.AddHostedService<NetworkGuard>();
    })
    .Build()
    .Run();
