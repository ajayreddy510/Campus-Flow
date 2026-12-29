using CampusFlow.Web;
using CampusFlow.Web.Core;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var api = (builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5080").TrimEnd('/') + "/";
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(api), Timeout = TimeSpan.FromSeconds(120) });
builder.Services.AddScoped<Session>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<Session>());
builder.Services.AddScoped<ApiClient>();
builder.Services.AddScoped<ToastService>();
builder.Services.AddScoped<InboxState>();
builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();

await builder.Build().RunAsync();
