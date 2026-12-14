using Grading.GrpcService;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.ListenAnyIP(5101, listen => listen.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http2));
builder.Services.AddGrpc();
builder.Services.AddSingleton<HistoryStore>();
builder.Services.AddSingleton<GradingService>();
builder.Services.AddSingleton<NotificationService>();
var app = builder.Build();
app.MapGrpcService<GradingService>();
app.MapGrpcService<NotificationService>();
app.MapGet("/", () => Results.Problem("This endpoint requires a gRPC client.", statusCode: 400));
app.Run();
