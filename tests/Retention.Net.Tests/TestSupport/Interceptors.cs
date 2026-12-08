using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Retention.Net.Tests.TestSupport;

internal enum CommandKind
{
    Other,
    Candidate,
    Count,
    Update,
    Delete,
}

internal sealed record CapturedCommand(string Text, IReadOnlyList<(string Name, object? Value)> Parameters, CommandKind Kind, int Sequence);

internal sealed class CommandLogInterceptor : DbCommandInterceptor
{
    private readonly Sequencer _sequencer;

    public CommandLogInterceptor(Sequencer? sequencer = null) => _sequencer = sequencer ?? new Sequencer();

    public List<CapturedCommand> Commands { get; } = new();

    public IEnumerable<CapturedCommand> SelectionPages => Commands.Where(c => c.Kind == CommandKind.Candidate);

    public IEnumerable<CapturedCommand> Mutations => Commands.Where(c => c.Kind is CommandKind.Update or CommandKind.Delete);

    public IEnumerable<CapturedCommand> Counts => Commands.Where(c => c.Kind == CommandKind.Count);

    public IReadOnlyList<object?> CursorValues() =>
        SelectionPages.Select(c => c.Parameters.FirstOrDefault(p => p.Name.Contains("LastKey", StringComparison.Ordinal)).Value).ToList();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    private void Record(DbCommand command)
    {
        string text = command.CommandText;
        var parameters = command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, (object?)(p.Value is DBNull ? null : p.Value))).ToList();
        Commands.Add(new CapturedCommand(text, parameters, Classify(text), _sequencer.Next()));
    }

    private static CommandKind Classify(string text)
    {
        if (text.Contains(RetentionConstants.CandidateQueryTag, StringComparison.Ordinal))
        {
            return CommandKind.Candidate;
        }

        if (text.Contains(RetentionConstants.CountQueryTag, StringComparison.Ordinal))
        {
            return CommandKind.Count;
        }

        string body = string.Join("\n", text.Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal))).TrimStart();
        if (body.StartsWith("UPDATE", StringComparison.Ordinal))
        {
            return CommandKind.Update;
        }

        return body.StartsWith("DELETE", StringComparison.Ordinal) ? CommandKind.Delete : CommandKind.Other;
    }
}

internal sealed class CommitLogInterceptor : DbTransactionInterceptor
{
    public int Commits { get; private set; }

    public int Rollbacks { get; private set; }

    public Action<DbContext>? OnCommitted { get; set; }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Commits++;
        if (eventData.Context is not null)
        {
            OnCommitted?.Invoke(eventData.Context);
        }

        return Task.CompletedTask;
    }

    public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Rollbacks++;
        return Task.CompletedTask;
    }

    public void Reset()
    {
        Commits = 0;
        Rollbacks = 0;
    }
}
