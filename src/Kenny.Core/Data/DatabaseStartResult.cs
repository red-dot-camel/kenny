namespace Kenny.Core.Data;

/// <summary>The outcome of <see cref="DatabaseStartup"/>. Kenny starts only on <see cref="Ready"/>.</summary>
public enum DatabaseStartResult
{
    /// <summary>Connected and migrated.</summary>
    Ready,

    /// <summary>The <c>Kenny:Database</c> settings are incomplete.</summary>
    InvalidSettings,

    /// <summary>The password file is missing or empty.</summary>
    NoPassword,

    /// <summary>No connection within <see cref="DatabaseTimings.StartupWait"/>.</summary>
    Unreachable,

    /// <summary>The server answered but refused the connection, such as a wrong password or a missing database.</summary>
    Refused,

    /// <summary>Connected, but a migration failed.</summary>
    MigrationFailed,
}
