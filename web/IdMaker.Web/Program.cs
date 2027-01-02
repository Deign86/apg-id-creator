using System.Runtime.Versioning;
using IdMaker.Web;
using IdMaker.Web.Platform;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

[assembly: SupportedOSPlatform("browser")]

// browser.js and the sign-in kept here are wanted by the first thing drawn, so they come first
await Browser.Load();
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddSingleton(await BrowserKeeper.Open());
builder.RootComponents.Add<Window>("#app");
await builder.Build().RunAsync();
