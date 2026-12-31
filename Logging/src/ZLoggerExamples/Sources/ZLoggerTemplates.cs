

using Microsoft.Extensions.Logging;
using Mis.Text;
using ZLogger;

namespace Mis.ZLoggerExamples;

public static partial class ZLoggerTemplates
{
    internal const int BatchIdsEventId = 1001;
    internal const int BatchIdsStringEventId = 1101;
    internal const int MetricsEventId = 1002;
    internal const int AmountsEventId = 1003;
    internal const int OrdersEventId = 1004;
    internal const int DebugTraceEventId = 1005;

    [ZLoggerMessage(
        EventId = BatchIdsEventId,
        Level = LogLevel.Information,
        Message = "Batch IDs (char array): {Ids}")]
    public static partial void ZLogBatchIds(
        this ILogger logger,
        CharArrayJoinFormatter<int> ids);

    [ZLoggerMessage(
        EventId = BatchIdsStringEventId,
        Level = LogLevel.Information,
        Message = "Batch IDs (string.Join): {Ids}")]
    public static partial void ZLogBatchIdsString(
        this ILogger logger,
        string ids);

    [ZLoggerMessage(
        EventId = MetricsEventId,
        Level = LogLevel.Information,
        Message = "Metrics (utf8 array): {Metrics}")]
    public static partial void ZLogMetrics(
        this ILogger logger,
        Utf8ArrayJoinFormatter<int> metrics);

    [ZLoggerMessage(
        EventId = AmountsEventId,
        Level = LogLevel.Information,
        Message = "Amounts ({Currency}): {Amounts:F2}")]
    public static partial void ZLogAmounts(
        this ILogger logger,
        string currency,
        CharListJoinFormatter<double> amounts);

    [ZLoggerMessage(
        EventId = OrdersEventId,
        Level = LogLevel.Information,
        Message = "Orders (utf8 array): {Orders}")]
    public static partial void ZLogOrders(
        this ILogger logger,
        Utf8ArrayJoinFormatter<OrderCode> orders);

    [ZLoggerMessage(
        EventId = DebugTraceEventId,
        Level = LogLevel.Debug,
        Message = "Debug detail: {Items}")]
    public static partial void ZLogDebugDetail(
        this ILogger logger,
        CharArrayJoinFormatter<int> items);
}
