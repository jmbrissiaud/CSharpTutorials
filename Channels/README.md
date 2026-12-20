# Channels — `System.Threading.Channels` Tutorial (.NET)

This tutorial focuses on concurrent producer-consumer pipelines built with .NET's `System.Threading.Channels`. A kitchen simulation makes the channel behavior concrete: dining-room code submits commands, kitchen workers consume orders, and status events flow back to the application.

The sample uses bidirectional gRPC over Kestrel/HTTP/2 to connect its dining-room and kitchen components. gRPC is the transport around the pipelines; the channel queues, bounded capacity, backpressure, completion, and cancellation are the central topics.

## Channel topology

| Pipeline | Channel configuration | Producers and consumers |
|---|---|---|
| Dining-room commands | Bounded capacity 20, `FullMode.Wait`, single reader | Order/cancel calls write commands; the stream send loop reads them. |
| Kitchen orders | Bounded capacity 10, `FullMode.Wait`, multiple readers | The gRPC service enqueues tickets; two cook workers consume them. |
| Kitchen events per client | Unbounded, single reader | The kitchen writes status/alert events; a stream writer reads and sends them. |
| Dining-room status updates and alerts | Unbounded | The dining-room service publishes events; `Program.cs` consumers read and log them. |

The bounded channels demonstrate backpressure: writers await available capacity instead of growing the queue indefinitely. The unbounded event channels keep producers from waiting for the application consumer, but can grow without limit if that consumer falls behind.

## Concepts demonstrated

* **Producer-consumer coordination**: `ChannelWriter<T>` publishes work and `ChannelReader<T>.ReadAllAsync()` consumes it asynchronously.
* **Bounded capacity and backpressure**: The command and kitchen-order channels use `FullMode.Wait`; the demo records submission latency and burst latency percentiles.
* **Multiple consumers**: Two kitchen workers read the same order channel and prepare tickets concurrently.
* **Completion and cancellation**: Writers complete channels during shutdown; readers use cancellation tokens so workers and consumers can stop cleanly.
* **Channel boundaries**: The kitchen queue decouples incoming gRPC messages from worker processing; per-client event channels decouple kitchen events from gRPC response writes.

The protobuf contract keeps dish names as strings. `DishNames` centralizes the known names, and `DishCatalog` provides a preparation duration for each dish; an order's duration is the sum of its dish durations.

## Supporting resilience scenarios

`Program.cs` also runs scenarios that exercise the pipelines:

1. **Initial batch (`ORD-001`..`ORD-004`)**: Submit four dishes for parallel preparation.
2. **Active cancellation (`ORD-003`)**: Cancel an order while it is queued or being prepared.
3. **Out-of-band stock alert**: Broadcast a truffle shortage without putting the alert in the order queue.
4. **Late cancellation (`ORD-001`)**: Attempt to cancel an order after it has reached a terminal state.
5. **Duplicate order (`ORD-005`)**: Replay the known state for an order that is submitted again.
6. **Disconnect and reconnect (`ORD-006`)**: Simulate a stream interruption and replay an unacknowledged order.
7. **Burst and drain (`BURST-100`..`BURST-159`)**: Submit 60 orders, measure backpressure, and wait for the kitchen to drain.
8. **Shutdown**: Complete the outgoing channel, wait briefly for acknowledgments, and stop the host.

The client uses at-least-once replay and the kitchen uses an in-memory bounded LRU workflow tracker for deduplication. The tracker has a 10,000-entry capacity, a 2-minute TTL for queued/in-preparation entries, and a 30-minute TTL for terminal entries. It is not durable or shared across processes; an expired or evicted entry can be treated as a new order. Replayed messages may interleave with newer traffic, and a terminal order may be replayed if its acknowledgment has not yet been received.

## Run

From the `Channels` directory:

```shell
dotnet run --project src/Channels.csproj
dotnet test tests/Channels.Tests.csproj
```
