using System.Diagnostics;
using System.Threading.Channels;

namespace LedgerLite.Api.Imports;

// WHY: Channel<T> is an in-memory queue — bounded here to apply backpressure
// (if producers outpace the consumer, writes block instead of growing memory unbounded).
public class ImportQueue
{
    private readonly Channel<ImportJob> _channel = Channel.CreateBounded<ImportJob>(
        new BoundedChannelOptions(capacity: 50)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

    public ChannelWriter<ImportJob> Writer => _channel.Writer;
    public ChannelReader<ImportJob> Reader => _channel.Reader;
}
public record ImportJob(
    Guid ImportBatchId,
    string FilePath,
    ActivityContext ParentContext);