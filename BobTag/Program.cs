using BobTag.Services;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);

// An album of MP3s can easily exceed the default 30 MB request limit.
const long maxUploadBytes = 2L * 1024 * 1024 * 1024; // 2 GB
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxUploadBytes);
builder.Services.Configure<IISServerOptions>(o => o.MaxRequestBodySize = maxUploadBytes);
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUploadBytes);

// Add services to the container.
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

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
