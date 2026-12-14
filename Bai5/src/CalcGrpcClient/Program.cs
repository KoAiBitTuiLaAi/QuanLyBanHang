using CalcGrpc;
using Grpc.Core;
using Grpc.Net.Client;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
var serverUrl = args.Length > 0 ? args[0] : "http://localhost:5200";
using var channel = GrpcChannel.ForAddress(serverUrl);
var client = new Calculator.CalculatorClient(channel);

var add = await client.AddAsync(new CalcRequest { A = 10, B = 20 });
var subtract = await client.SubtractAsync(new CalcRequest { A = 10, B = 3 });
var multiply = await client.MultiplyAsync(new CalcRequest { A = 7, B = 8 });
var divide = await client.DivideAsync(new CalcRequest { A = 100, B = 4 });
Console.WriteLine($"Add(10, 20) = {add.Result}");
Console.WriteLine($"Subtract(10, 3) = {subtract.Result}");
Console.WriteLine($"Multiply(7, 8) = {multiply.Result}");
Console.WriteLine($"Divide(100, 4) = {divide.Result}");

try
{
    await client.DivideAsync(new CalcRequest { A = 10, B = 0 });
}
catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
{
    Console.WriteLine($"Divide(10, 0) -> {ex.StatusCode}: {ex.Status.Detail}");
}

try
{
    await client.AddAsync(new CalcRequest { A = 1, B = 2 },
        deadline: DateTime.UtcNow.AddMilliseconds(-1));
}
catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
{
    Console.WriteLine("Lời gọi quá hạn -> DeadlineExceeded");
}

using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    try
    {
        await client.AddAsync(new CalcRequest { A = 3, B = 4 }, cancellationToken: cancelled.Token);
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled)
    {
        Console.WriteLine("Lời gọi bị hủy -> Cancelled");
    }
}

Console.WriteLine("Server streaming: bảng cửu chương 7");
using (var table = client.MultiplicationTable(new TableRequest { Number = 7, DelayMs = 50 },
    deadline: DateTime.UtcNow.AddSeconds(3)))
{
    await foreach (var row in table.ResponseStream.ReadAllAsync()) Console.WriteLine(row.Line);
}

Console.WriteLine("Server streaming bị cắt giữa chừng");
try
{
    using var shortTable = client.MultiplicationTable(new TableRequest { Number = 9, DelayMs = 200 },
        deadline: DateTime.UtcNow.AddMilliseconds(700));
    await foreach (var row in shortTable.ResponseStream.ReadAllAsync()) Console.WriteLine(row.Line);
}
catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
{
    Console.WriteLine("Luồng đã hết deadline trước khi gửi đủ 10 dòng.");
}
