using System.Collections.Concurrent;

namespace WinForge.Core.Events;

/// <summary>
/// Marker interface for all WinForge events.
/// </summary>
public interface IEvent
{
    DateTime Timestamp { get; }
}

/// <summary>
/// Central Event Bus for WinForge.
/// Modules and services decouple completely by communicating via strongly typed events.
/// </summary>
public interface IEventBus
{
    void Publish<TEvent>(TEvent @event) where TEvent : IEvent;
    Task PublishAsync<TEvent>(TEvent @event) where TEvent : IEvent;
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent;
    IDisposable SubscribeAsync<TEvent>(Func<TEvent, Task> handler) where TEvent : IEvent;
}

public class EventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _syncHandlers = new();
    private readonly ConcurrentDictionary<Type, List<Func<object, Task>>> _asyncHandlers = new();
    private readonly object _lock = new();

    public void Publish<TEvent>(TEvent @event) where TEvent : IEvent
    {
        var type = typeof(TEvent);

        if (_syncHandlers.TryGetValue(type, out var syncList))
        {
            Delegate[] handlers;
            lock (_lock)
            {
                handlers = syncList.ToArray();
            }

            foreach (var handler in handlers)
            {
                try
                {
                    ((Action<TEvent>)handler)(@event);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[EventBus] Error in sync handler for {type.Name}: {ex}");
                }
            }
        }

        if (_asyncHandlers.TryGetValue(type, out var asyncList))
        {
            Func<object, Task>[] handlers;
            lock (_lock)
            {
                handlers = asyncList.ToArray();
            }

            foreach (var handler in handlers)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await handler(@event);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[EventBus] Error in async handler for {type.Name}: {ex}");
                    }
                });
            }
        }
    }

    public async Task PublishAsync<TEvent>(TEvent @event) where TEvent : IEvent
    {
        Publish(@event);
        await Task.CompletedTask;
    }

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent
    {
        var type = typeof(TEvent);
        lock (_lock)
        {
            var list = _syncHandlers.GetOrAdd(type, _ => new List<Delegate>());
            list.Add(handler);
        }

        return new Unsubscriber(() =>
        {
            lock (_lock)
            {
                if (_syncHandlers.TryGetValue(type, out var list))
                {
                    list.Remove(handler);
                }
            }
        });
    }

    public IDisposable SubscribeAsync<TEvent>(Func<TEvent, Task> handler) where TEvent : IEvent
    {
        var type = typeof(TEvent);
        Func<object, Task> wrapped = obj => handler((TEvent)obj);

        lock (_lock)
        {
            var list = _asyncHandlers.GetOrAdd(type, _ => new List<Func<object, Task>>());
            list.Add(wrapped);
        }

        return new Unsubscriber(() =>
        {
            lock (_lock)
            {
                if (_asyncHandlers.TryGetValue(type, out var list))
                {
                    list.Remove(wrapped);
                }
            }
        });
    }

    private sealed class Unsubscriber : IDisposable
    {
        private readonly Action _unsubscribe;
        private bool _disposed;

        public Unsubscriber(Action unsubscribe) => _unsubscribe = unsubscribe;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                _unsubscribe();
            }
        }
    }
}
