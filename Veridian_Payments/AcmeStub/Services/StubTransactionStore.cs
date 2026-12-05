using System.Collections.Concurrent;
using AcmeStub.Models;

namespace AcmeStub.Services;

public sealed class StubTransactionStore
{
    private readonly ConcurrentDictionary<string, Tx> _byTransaction = new();
    private readonly ConcurrentDictionary<string, Tx> _byRrn = new();

    public bool TryGetByTransactionId(string transactionId, out Tx? tx) =>
        _byTransaction.TryGetValue(transactionId, out tx);

    public bool TryGetByRrn(string rrn, out Tx? tx) =>
        _byRrn.TryGetValue(rrn, out tx);

    public bool TryAddByRrn(string rrn, Tx tx) =>
        _byRrn.TryAdd(rrn, tx);

    public void SetByTransactionId(string transactionId, Tx tx) =>
        _byTransaction[transactionId] = tx;
}
