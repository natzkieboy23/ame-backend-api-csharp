namespace AmeSync.Qb;

/// <param name="refused">True only when QuickBooks certainly did not process the request.</param>
/// <param name="sessionLost">True when nothing more can be sent on this session.</param>
public sealed class QbException(string message, bool refused = false, bool sessionLost = false) : Exception(message)
{
    public bool Refused { get; } = refused;
    public bool SessionLost { get; } = sessionLost;
}

public interface IQbClient : IDisposable
{
    string QbXmlVersion { get; }
    /// <summary>Returns the response XML or throws <see cref="QbException"/>.</summary>
    string Send(string requestXml);
}
