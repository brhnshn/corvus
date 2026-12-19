using System.Text.Json.Serialization;

namespace Corvus.Api.Models;

[Flags]
public enum HostFeature { None = 0, Docker = 1, Systemd = 2, Terminal = 4, Files = 8 }

public sealed record SetupPolicy(
    [property: JsonRequired] bool Docker, [property: JsonRequired] bool Systemd,
    [property: JsonRequired] bool Terminal, [property: JsonRequired] bool Files)
{
    internal HostFeature Flags => (Docker ? HostFeature.Docker : 0) | (Systemd ? HostFeature.Systemd : 0)
        | (Terminal ? HostFeature.Terminal : 0) | (Files ? HostFeature.Files : 0);

    internal static SetupPolicy From(HostFeature flags) => new(flags.HasFlag(HostFeature.Docker),
        flags.HasFlag(HostFeature.Systemd), flags.HasFlag(HostFeature.Terminal), flags.HasFlag(HostFeature.Files));
}

public sealed record SetupStatus(bool NeedsClaim, bool InProgress, int Step, int Revision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] SetupPolicy? Policy);
public sealed record SetupClaim(string Username, string Password, string Code);
public sealed record SetupUpdate([property: JsonRequired] int Revision, int Step, SetupPolicy Policy);
public sealed record SetupComplete([property: JsonRequired] int Revision);
public sealed record SetupChecks(bool Docker, bool Database, bool Systemd, bool Terminal, bool Files,
    string ServerTime, string Version, string SystemId);
