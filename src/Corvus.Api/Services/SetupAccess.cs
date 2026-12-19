using Corvus.Api.Data;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

// The Hub is the only writer of policy. CLI code rotation does not change permissions.
public sealed class SetupAccess(SetupStore store)
{
    private sealed record Snapshot(SetupStatus State, CancellationTokenSource Stop);
    private readonly object gate = new();
    private volatile Snapshot snapshot = new(store.Read(), new());
    public SetupStatus Status => snapshot.State;

    public bool Claim(SetupClaim claim)
    {
        lock (gate)
        {
            if (!snapshot.State.NeedsClaim || !store.Claim(claim)) return false;
            snapshot = new(store.Read(),new());
            return true;
        }
    }

    public SetupStatus? Save(int revision, int step, SetupPolicy? policy, string user)
    {
        CancellationTokenSource? cancel = null;
        SetupStatus? result;
        lock (gate)
        {
            result = store.Update(revision,step,policy,user);
            if (result is null) return null;
            if (result.Policy != snapshot.State.Policy) cancel = snapshot.Stop;
            snapshot = new(result,cancel is null ? snapshot.Stop : new());
        }
        cancel?.Cancel();
        return result;
    }

    public bool Allowed(HostFeature feature, out CancellationToken stop)
    {
        var current = snapshot;
        stop = feature == HostFeature.None ? default : current.Stop.Token;
        return current.State.Step == 0 || (!current.State.NeedsClaim &&
            (feature == HostFeature.None || current.State.Policy!.Flags.HasFlag(feature)));
    }
}
