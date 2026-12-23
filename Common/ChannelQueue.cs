using System;
using System.Runtime.Remoting.Channels;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace VisionControlNet
{
    /// <summary>
    /// 基于 Channel 的线程安全有界队列。
    /// 支持同步阻塞、异步等待、超时、Try 操作。
    /// </summary>
    public sealed class ChannelQueue<T>
    {
        private readonly Channel<T> _channel;

        /// <summary>
        /// 创建有界队列。
        /// </summary>
        /// <param name="capacity">最大容量，必须大于 0</param>
        /// <param name="fullMode">
        /// 队列满时的策略：
        /// Wait = 异步/同步等待（背压，推荐）
        /// DropOldest = 丢弃最旧数据
        /// DropNewest = 丢弃最新数据
        /// DropWrite = 丢弃当前写入
        /// </param>
        public ChannelQueue(int capacity, BoundedChannelFullMode fullMode = BoundedChannelFullMode.Wait)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));

            _channel = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
            {
                FullMode = fullMode,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
        }

        /// <summary>无界队列（不推荐长期运行，仅在明确数据量有限时使用）。</summary>
        public ChannelQueue()
        {
            _channel = Channel.CreateUnbounded<T>(new UnboundedChannelOptions
            {
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
        }

        /// <summary>队列当前大致数量（仅用于监控，不是精确值）。</summary>
        public int Count => _channel.Reader.Count;

        /// <summary>是否已完成（不再允许写入）。</summary>
        public bool IsCompleted => _channel.Reader.Completion.IsCompleted;

        // ================= 异步写入 =================

        /// <summary>异步写入，队列满时异步等待。</summary>
        public ValueTask WriteAsync(T item, CancellationToken ct = default)
        {
            return _channel.Writer.WriteAsync(item, ct);
        }

        /// <summary>尝试写入，队列满时立即返回 false（适合丢帧场景）。</summary>
        public bool TryWrite(T item)
        {
            return _channel.Writer.TryWrite(item);
        }

        // ================= 同步阻塞读取 =================

        /// <summary>
        /// 同步阻塞读取（适合传统 Thread 消费者）。
        /// 队列空时阻塞当前线程，直到有数据或取消。
        /// </summary>
        public bool TryReadBlocking(out T item, CancellationToken ct = default)
        {
            try
            {
                item = _channel.Reader.ReadAsync(ct).AsTask().GetAwaiter().GetResult();
                return true;
            }
            catch (OperationCanceledException)
            {
                item = default;
                return false;
            }
            catch (ChannelClosedException)
            {
                item = default;
                return false;
            }
        }

        /// <summary>
        /// 同步阻塞读取，带超时（毫秒）。
        /// </summary>
        public bool TryReadBlocking(out T item, int timeoutMs, CancellationToken ct = default)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(timeoutMs);
                return TryReadBlocking(out item, cts.Token);
            }
        }

        // ================= 异步读取 =================

        /// <summary>异步读取，队列空时异步等待。</summary>
        public ValueTask<T> ReadAsync(CancellationToken ct = default)
        {
            return _channel.Reader.ReadAsync(ct);
        }

        /// <summary>尝试非阻塞读取。</summary>
        public bool TryRead(out T item)
        {
            return _channel.Reader.TryRead(out item);
        }

        // ================= 生命周期 =================

        /// <summary>通知写入完成：消费者读完剩余数据后会退出。</summary>
        public void Complete()
        {
            _channel.Writer.TryComplete();
        }

        /// <summary>清空队列并通知完成（程序退出/重新加载 VPP 时用）。 直接关闭当前队列，如果需要使用则重新new</summary>
        public void ClearAndComplete()
        {
            while (_channel.Reader.TryRead(out _)) { }
            _channel.Writer.TryComplete();
        }

        /// <summary>清空队列但不关闭，之后仍可继续写入。</summary>
        public void Clear()
        {
            while (_channel.Reader.TryRead(out _)) { }
        }
    }
}