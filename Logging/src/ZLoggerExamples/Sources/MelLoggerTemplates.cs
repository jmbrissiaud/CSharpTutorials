

using Microsoft.Extensions.Logging;
using Mis.Text;

namespace Mis.ZLoggerExamples;

public static partial class MelLoggerTemplates
{
    internal const int BatchIdsEventId = 1001;
    internal const int BatchIdsStringEventId = 1101;
    internal const int MetricsEventId = 1002;
    internal const int AmountsEventId = 1003;
    internal const int OrdersEventId = 1004;
    internal const int DebugTraceEventId = 1005;

    [LoggerMessage(
        EventId = BatchIdsEventId,
        Level = LogLevel.Information,
        Message = "Batch IDs (char array): {Ids}")]
    public static partial void MelLogBatchIds(
        this ILogger logger,
        CharArrayJoinFormatter<int> ids);

    [LoggerMessage(
        EventId = BatchIdsStringEventId,
        Level = LogLevel.Information,
        Message = "Batch IDs (string.Join): {Ids}")]
    public static partial void MelLogBatchIdsString(
        this ILogger logger,
        string ids);

    [LoggerMessage(
        EventId = MetricsEventId,
        Level = LogLevel.Information,
        Message = "Metrics (utf8 array): {Metrics}")]
    public static partial void MelLogMetrics(
        this ILogger logger,
        Utf8ArrayJoinFormatter<int> metrics);

    [LoggerMessage(
        EventId = AmountsEventId,
        Level = LogLevel.Information,
        Message = "Amounts ({Currency}): {Amounts:F2}")]
    public static partial void MelLogAmounts(
        this ILogger logger,
        string currency,
        CharListJoinFormatter<double> amounts);

    [LoggerMessage(
        EventId = OrdersEventId,
        Level = LogLevel.Information,
        Message = "Orders (utf8 array): {Orders}")]
    public static partial void MelLogOrders(
        this ILogger logger,
        Utf8ArrayJoinFormatter<OrderCode> orders);

    [LoggerMessage(
        EventId = DebugTraceEventId,
        Level = LogLevel.Debug,
        Message = "Debug detail: {Items}")]
    public static partial void MelLogDebugDetail(
        this ILogger logger,
        CharArrayJoinFormatter<int> items);
}
