using CalcGrpcService;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
    options.ListenAnyIP(5200, listen => listen.Protocols = HttpProtocols.Http2));
builder.Services.AddGrpc();
var app = builder.Build();
app.MapGrpcService<CalculatorService>();
app.MapGet("/", () => Results.Ok(new { message = "CalcGrpcService đang chạy. Dùng máy khách gRPC." }));
app.Run();
