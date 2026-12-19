namespace Corvus.Api.Models;

public sealed record AutomationSpec(string ContainerId, string Action, int IntervalMinutes, int DailyMinute)
{
    internal bool Valid() => Systems.TerminalFrame.FullId(ContainerId) && Action is "start" or "restart" &&
        ((IntervalMinutes is >= 5 and <= 10080 && DailyMinute == -1) ||
         (IntervalMinutes == 0 && DailyMinute is >= 0 and < 1440));

    internal long Next(long now)
    {
        if (!Valid()) throw new InvalidOperationException();
        if (IntervalMinutes > 0) return now + IntervalMinutes * 60L;
        long today = now / 86400 * 86400 + DailyMinute * 60;
        return today > now ? today : today + 86400;
    }
}

public sealed record AutomationTask(string Id, string SystemId, AutomationSpec Spec, string Owner,
    bool Enabled, long Due, long Revision, bool Running);
public sealed record AutomationRun(string Id, string TaskId, string Actor, bool Manual, long Started, long? Finished, string Outcome);
public sealed record AutomationTarget(string Id, string Name);
public sealed record AutomationPage(string SystemId, bool Online, AutomationTask[] Tasks, AutomationRun[] Runs, AutomationTarget[] Targets);
public sealed record AutomationChange(long Revision, string Confirmation);
