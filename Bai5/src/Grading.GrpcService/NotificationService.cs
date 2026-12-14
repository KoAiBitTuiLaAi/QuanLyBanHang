using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using EduSubmit.Notifications;
using Grpc.Core;

namespace Grading.GrpcService;

public sealed class NotificationService : EduSubmit.Notifications.NotificationService.NotificationServiceBase
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Channel<Notification>>> _subscribers = new(StringComparer.OrdinalIgnoreCase);

    public override Task<SendNotificationReply> SendNotification(SendNotificationRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId) || string.IsNullOrWhiteSpace(request.Message)
            || request.Kind == NotificationKind.Unspecified)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "studentId, kind, and message are required."));
        var item = new Notification
        {
            NotificationId = Guid.NewGuid().ToString("N"), StudentId = request.StudentId.Trim(),
            Kind = request.Kind, Message = request.Message.Trim(), CreatedAtUtc = DateTimeOffset.UtcNow.ToString("O")
        };
        if (_subscribers.TryGetValue(item.StudentId, out var channels))
            foreach (var channel in channels.Values) channel.Writer.TryWrite(item.Clone());
        return Task.FromResult(new SendNotificationReply { NotificationId = item.NotificationId });
    }

    public override async Task WatchNotifications(WatchNotificationsRequest request,
        IServerStreamWriter<Notification> responseStream, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "studentId is required."));
        var studentId = request.StudentId.Trim();
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<Notification>(new BoundedChannelOptions(64)
        { FullMode = BoundedChannelFullMode.DropOldest });
        var bucket = _subscribers.GetOrAdd(studentId, _ => new());
        bucket[id] = channel;
        try
        {
            await foreach (var notification in channel.Reader.ReadAllAsync(context.CancellationToken))
                await responseStream.WriteAsync(notification, context.CancellationToken);
        }
        finally
        {
            bucket.TryRemove(id, out _);
            if (bucket.IsEmpty) _subscribers.TryRemove(new KeyValuePair<string, ConcurrentDictionary<Guid, Channel<Notification>>>(studentId, bucket));
            channel.Writer.TryComplete();
        }
    }
}
