using CalcGrpc;
using Grpc.Core;

namespace CalcGrpcService;

public sealed class CalculatorService : Calculator.CalculatorBase
{
    public override Task<CalcReply> Add(CalcRequest request, ServerCallContext context) =>
        Task.FromResult(new CalcReply { Result = request.A + request.B });

    public override Task<CalcReply> Subtract(CalcRequest request, ServerCallContext context) =>
        Task.FromResult(new CalcReply { Result = request.A - request.B });

    public override Task<CalcReply> Multiply(CalcRequest request, ServerCallContext context) =>
        Task.FromResult(new CalcReply { Result = request.A * request.B });

    public override Task<CalcReply> Divide(CalcRequest request, ServerCallContext context)
    {
        if (request.B == 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Khong the chia cho 0."));
        return Task.FromResult(new CalcReply { Result = request.A / request.B });
    }

    public override async Task MultiplicationTable(TableRequest request,
        IServerStreamWriter<TableRow> responseStream, ServerCallContext context)
    {
        if (request.Number is < 1 or > 9 || request.DelayMs is < 0 or > 5000)
            throw new RpcException(new Status(StatusCode.InvalidArgument,
                "So phai tu 1 den 9 va delay_ms phai tu 0 den 5000."));

        for (var step = 1; step <= 10; step++)
        {
            await responseStream.WriteAsync(new TableRow
                { Step = step, Line = $"{request.Number} x {step} = {request.Number * step}" }, context.CancellationToken);
            if (request.DelayMs > 0)
                await Task.Delay(request.DelayMs, context.CancellationToken);
        }
    }
}
