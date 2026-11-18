using BobTag.Desktop;
using BobTag.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace BobTag;

/// <summary>
/// BobTag runs in one of two modes:
/// <list type="bullet">
/// <item>Desktop (default): the web app runs privately on 127.0.0.1 and is shown in a WebView2 window.</item>
/// <item>Browser (<c>--browser</c>): runs as an ordinary website, e.g. for development in a normal browser.</item>
/// </list>
/// </summary>
public static class Program
{
    private const string BrowserSwitch = "--browser";

    // WinForms and WebView2 need a single-threaded apartment, so Main is synchronous and marked STAThread.
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains(BrowserSwitch, StringComparer.OrdinalIgnoreCase))
            BuildApp(args.Where(a => !a.Equals(BrowserSwitch, StringComparison.OrdinalIgnoreCase)).ToArray(), desktop: false).Run();
        else
            RunDesktop(args);
    }

    private static void RunDesktop(string[] args)
    {
        var app = BuildApp(args, desktop: true);
        app.Start();
        try
        {
            var address = app.Services.GetRequiredService<IServer>()
                .Features.GetRequiredFeature<IServerAddressesFeature>()
                .Addresses.First();
            DesktopHost.Run(new Uri(address));
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static WebApplication BuildApp(string[] args, bool desktop)
    {
        // A published exe has wwwroot next to it (or in its single-file extraction folder): use that, not whatever
        // folder the exe happened to be started from. Development runs keep the default (the project folder).
        var appFolderHasWebRoot = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = appFolderHasWebRoot ? AppContext.BaseDirectory : null,
        });

        // Not running from published output (e.g. dotnet run without a Development launch profile):
        // map wwwroot and the scoped CSS bundle from the project, as Development mode does automatically.
        if (!appFolderHasWebRoot && !builder.Environment.IsDevelopment())
            builder.WebHost.UseStaticWebAssets();

        if (desktop)
        {
            // Local machine only, on any free port.
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }

        // An album of MP3s can easily exceed the default 30 MB request limit.
        const long maxUploadBytes = 2L * 1024 * 1024 * 1024; // 2 GB
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxUploadBytes);
        builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUploadBytes);

        builder.Services.AddRazorPages();
        builder.Services.AddSingleton<BatchStore>();

        // MusicBrainz asks apps to identify themselves; MusicBrainz:Contact (email or URL) is optional.
        builder.Services.AddHttpClient<MusicBrainzClient>(client =>
        {
            var contact = builder.Configuration["MusicBrainz:Contact"];
            client.BaseAddress = new Uri("https://musicbrainz.org/ws/2/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                string.IsNullOrWhiteSpace(contact) ? "BobTag/1.0" : $"BobTag/1.0 ({contact})");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            client.Timeout = TimeSpan.FromSeconds(20);
        });

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
            if (!desktop)
                app.UseHsts();
        }

        if (!desktop)
            app.UseHttpsRedirection();

        app.UseRouting();
        app.UseAuthorization();

        app.MapStaticAssets();
        app.MapRazorPages()
           .WithStaticAssets();

        // Tidy up uploaded batches when the app closes.
        app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<BatchStore>().DeleteCreatedBatches());

        return app;
    }
}
