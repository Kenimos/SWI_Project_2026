using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace ParkingReservation.Api.Tests;

internal sealed record TestLogEntry(LogLevel Level, string Message);

internal sealed class TestLogger<T> : ILogger<T>
{
    private readonly List<TestLogEntry> _entries = [];

    public IReadOnlyList<TestLogEntry> Entries => _entries;

    IDisposable? ILogger.BeginScope<TState>(TState state) => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    void ILogger.Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        _entries.Add(new TestLogEntry(logLevel, formatter(state, exception)));
    }
}

internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<TestLogEntry> _entries = new();

    public IReadOnlyCollection<TestLogEntry> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(_entries);

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(ConcurrentQueue<TestLogEntry> entries) : ILogger
    {
        IDisposable? ILogger.BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        void ILogger.Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Enqueue(new TestLogEntry(logLevel, formatter(state, exception)));
        }
    }
}
