namespace AmeSync.Qb;

public sealed class QbClient : IQbClient
{
    private readonly QbSessionService _session = new();
    public string QbXmlVersion { get; private set; } = QbVersion.Fallback;
    public QbConnectionInfo? Info { get; private set; }

    private QbClient() { }

    /// <summary>Blocking: call from a background thread.</summary>
    public static QbClient Open(string companyFile, int timeoutSeconds)
    {
        var client = new QbClient();
        try
        {
            client._session.RequestTimeout = QbRequestTimeout.FromConfig(timeoutSeconds);
            if (!client._session.BeginSession(companyFile, out var error))
                throw new QbException(QbErrorMapper.DescribeForConnect(error, companyFile), refused: true, sessionLost: true);
            var host = client.Send(QbVersion.HostQueryXml);
            client.QbXmlVersion = QbVersion.Pick(host);
            client.Info = QbConnectionCheck.Parse(host, client.Send(QbConnectionCheck.CompanyQueryFor(client.QbXmlVersion)));
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    public string Send(string requestXml)
    {
        var response = _session.SendRequest(requestXml);
        if (!string.IsNullOrWhiteSpace(response)) return response;
        var raw = _session.LastError;
        var refused = QbErrorMapper.IsParseError(raw);
        throw new QbException(
            string.IsNullOrWhiteSpace(raw) ? "QuickBooks returned an empty answer." : QbErrorMapper.Describe(raw),
            refused, sessionLost: !refused);
    }

    public void Dispose() => _session.Dispose();
}
