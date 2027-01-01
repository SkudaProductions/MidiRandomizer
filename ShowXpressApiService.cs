using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MidiRandomizer;

public sealed record ShowXpressButton(string PageName, string Name);

public sealed class ShowXpressApiService : IAsyncDisposable
{
    private const string ButtonMessagePrefix = "showxpress:";
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ButtonEchoWindow = TimeSpan.FromMilliseconds(500);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _outboundPressLock = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _outboundPresses = new(StringComparer.Ordinal);
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readCancellation;
    private Task? _readTask;
    private TaskCompletionSource<string>? _loginResponse;
    private TaskCompletionSource<IReadOnlyList<ShowXpressButton>>? _buttonListResponse;
    private volatile bool _isConnected;

    public event Action<string>? ButtonPressed;
    public event Action<string>? StatusChanged;

    public bool IsConnected => _isConnected;
    public string Status { get; private set; } = "Disconnected";
    public IReadOnlyList<ShowXpressButton> AvailableButtons { get; private set; } = [];
    public IReadOnlyList<string> AvailablePages => AvailableButtons
        .Select(button => button.PageName)
        .Where(pageName => !string.IsNullOrWhiteSpace(pageName))
        .Distinct(StringComparer.Ordinal)
        .ToList();

    public IReadOnlyList<string> GetButtonMessageKeysForPage(string pageName)
    {
        if (string.IsNullOrWhiteSpace(pageName))
            return [];

        return AvailableButtons
            .Where(button => string.Equals(button.PageName, pageName, StringComparison.Ordinal))
            .Select(button => CreateButtonMessageKey(button.Name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public static string CreateButtonMessageKey(string buttonName) =>
        ButtonMessagePrefix + buttonName;

    public static bool IsButtonMessageKey(string message) =>
        message.StartsWith(ButtonMessagePrefix, StringComparison.Ordinal);

    public static string GetButtonNameFromMessageKey(string message)
    {
        if (!IsButtonMessageKey(message))
            throw new ArgumentException("The message is not a ShowXpress button key.", nameof(message));
        return message[ButtonMessagePrefix.Length..];
    }

    public async Task ConnectAsync(
        string host,
        int port,
        string applicationName,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("A ShowXpress host is required.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "The port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(applicationName))
            throw new ArgumentException("An application name is required.", nameof(applicationName));
        ValidateProtocolValue(applicationName, nameof(applicationName));
        ValidateProtocolValue(password, nameof(password));

        await DisconnectAsync();
        SetStatus("Connecting…");

        var client = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ResponseTimeout);
            await client.ConnectAsync(host.Trim(), port, timeout.Token);

            var stream = client.GetStream();
            var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true);
            var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };
            var loginResponse = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var readCancellation = new CancellationTokenSource();

            _client = client;
            _reader = reader;
            _writer = writer;
            _loginResponse = loginResponse;
            _readCancellation = readCancellation;
            _readTask = ReadMessagesAsync(client, reader, readCancellation.Token);

            await SendLinesAsync([$"HELLO|{applicationName}|{password}"], timeout.Token);
            var response = await loginResponse.Task.WaitAsync(ResponseTimeout, cancellationToken);
            if (!string.Equals(response, "HELLO", StringComparison.Ordinal))
                throw new InvalidOperationException($"ShowXpress rejected the connection: {response}");

            _loginResponse = null;
            _isConnected = true;
            SetStatus($"Connected to {host.Trim()}:{port}");
        }
        catch (Exception ex)
        {
            await DisconnectAsync();
            SetStatus($"Connection failed: {ex.Message}");
            throw;
        }
    }

    public async Task<IReadOnlyList<ShowXpressButton>> RequestButtonListAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
            throw new InvalidOperationException("ShowXpress is not connected.");

        var response = new TaskCompletionSource<IReadOnlyList<ShowXpressButton>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _buttonListResponse, response, null) is not null)
            throw new InvalidOperationException("A ShowXpress button-list request is already in progress.");

        try
        {
            await SendLinesAsync(["BUTTON_LIST"], cancellationToken);
            var buttons = await response.Task.WaitAsync(ResponseTimeout, cancellationToken);
            AvailableButtons = buttons;
            return buttons;
        }
        finally
        {
            Interlocked.CompareExchange(ref _buttonListResponse, null, response);
        }
    }

    public Task PressAndReleaseButtonAsync(
        string buttonName,
        CancellationToken cancellationToken = default)
    {
        ValidateProtocolValue(buttonName, nameof(buttonName));
        if (string.IsNullOrWhiteSpace(buttonName))
            throw new ArgumentException("A ShowXpress button name is required.", nameof(buttonName));

        RegisterOutboundPress(buttonName);
        return SendLinesAsync(
            [$"BUTTON_PRESS|{buttonName}", $"BUTTON_RELEASE|{buttonName}"],
            cancellationToken);
    }

    private async Task SendLinesAsync(
        IReadOnlyList<string> lines,
        CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            var writer = _writer;
            if (writer is null || (!IsConnected && _loginResponse is null))
                throw new InvalidOperationException("ShowXpress is not connected.");

            foreach (var line in lines)
                await writer.WriteLineAsync(line.AsMemory(), cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReadMessagesAsync(
        TcpClient client,
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        StringBuilder? buttonListXml = null;
        Exception? connectionError = null;
        try
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (_loginResponse is { } loginResponse &&
                    (line == "HELLO" || line.StartsWith("ERROR|", StringComparison.Ordinal)))
                {
                    if (line == "HELLO")
                        loginResponse.TrySetResult(line);
                    else
                        loginResponse.TrySetException(new InvalidOperationException(line));
                    continue;
                }

                if (buttonListXml is not null || line.StartsWith("BUTTON_LIST|", StringComparison.Ordinal))
                {
                    if (buttonListXml is null)
                    {
                        buttonListXml = new StringBuilder();
                        buttonListXml.Append(line["BUTTON_LIST|".Length..]);
                    }
                    else if (buttonListXml.Length == 0)
                        buttonListXml.Append(line);
                    else
                        buttonListXml.AppendLine().Append(line);

                    if (buttonListXml.ToString().Contains("</buttons>", StringComparison.Ordinal))
                    {
                        CompleteButtonList(buttonListXml.ToString());
                        buttonListXml = null;
                    }
                    continue;
                }

                if (line.StartsWith("BUTTON_PRESS|", StringComparison.Ordinal))
                {
                    var buttonName = line["BUTTON_PRESS|".Length..].Trim();
                    if (IsValidProtocolValue(buttonName) &&
                        !string.IsNullOrWhiteSpace(buttonName) &&
                        !ConsumeOutboundPressEcho(buttonName))
                        ButtonPressed?.Invoke(buttonName);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException ex)
        {
            connectionError = ex;
        }
        catch (SocketException ex)
        {
            connectionError = ex;
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _loginResponse?.TrySetException(connectionError ??
                new IOException("The ShowXpress connection closed before login completed."));
            _buttonListResponse?.TrySetException(connectionError ??
                new IOException("The ShowXpress connection closed during the button-list request."));

            if (ReferenceEquals(_client, client))
            {
                _isConnected = false;
                AvailableButtons = [];
                SetStatus(connectionError is null
                    ? "Disconnected from ShowXpress"
                    : $"ShowXpress connection lost: {connectionError.Message}");
            }
        }
    }

    private void CompleteButtonList(string xml)
    {
        try
        {
            var buttons = ParseButtonList(xml);
            _buttonListResponse?.TrySetResult(buttons);
        }
        catch (XmlException ex)
        {
            _buttonListResponse?.TrySetException(
                new InvalidDataException("ShowXpress returned an invalid button list.", ex));
        }
        catch (InvalidDataException ex)
        {
            _buttonListResponse?.TrySetException(ex);
        }
    }

    public static IReadOnlyList<ShowXpressButton> ParseButtonList(string xml)
    {
        var document = XDocument.Parse(xml.TrimStart());
        if (document.Root?.Name.LocalName != "buttons")
            throw new InvalidDataException("The ShowXpress response did not contain a buttons list.");

        return document.Root
            .Descendants()
            .Where(element => element.Name.LocalName == "button")
            .Select(button =>
            {
                var page = button.Ancestors()
                    .FirstOrDefault(element => element.Name.LocalName == "page");
                var name = button.Value.Trim();
                var pageName = page?.Attributes()
                    .FirstOrDefault(attribute => attribute.Name.LocalName == "name")?.Value ?? string.Empty;
                return new ShowXpressButton(pageName, name);
            })
            .Where(button => !string.IsNullOrWhiteSpace(button.Name) &&
                             IsValidProtocolValue(button.Name))
            .ToList();
    }

    private static void ValidateProtocolValue(string value, string parameterName)
    {
        if (!IsValidProtocolValue(value))
            throw new ArgumentException(
                "The value cannot contain a pipe, carriage return, or line feed.",
                parameterName);
    }

    private static bool IsValidProtocolValue(string value) =>
        !value.Contains('|') && !value.Contains('\r') && !value.Contains('\n');

    private void RegisterOutboundPress(string buttonName)
    {
        lock (_outboundPressLock)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var entry in _outboundPresses.ToList())
            {
                while (entry.Value.Count > 0 && entry.Value.Peek() <= now)
                    entry.Value.Dequeue();
                if (entry.Value.Count == 0)
                    _outboundPresses.Remove(entry.Key);
            }

            if (!_outboundPresses.TryGetValue(buttonName, out var presses))
            {
                presses = new Queue<DateTimeOffset>();
                _outboundPresses.Add(buttonName, presses);
            }
            presses.Enqueue(DateTimeOffset.UtcNow + ButtonEchoWindow);
        }
    }

    private bool ConsumeOutboundPressEcho(string buttonName)
    {
        lock (_outboundPressLock)
        {
            if (!_outboundPresses.TryGetValue(buttonName, out var presses))
                return false;

            var now = DateTimeOffset.UtcNow;
            while (presses.Count > 0 && presses.Peek() <= now)
                presses.Dequeue();

            if (presses.Count == 0)
            {
                _outboundPresses.Remove(buttonName);
                return false;
            }

            presses.Dequeue();
            if (presses.Count == 0)
                _outboundPresses.Remove(buttonName);
            return true;
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    public async Task DisconnectAsync()
    {
        var client = _client;
        var readCancellation = _readCancellation;
        var readTask = _readTask;

        _isConnected = false;
        AvailableButtons = [];
        _client = null;
        _reader = null;
        _writer = null;
        _readCancellation = null;
        _readTask = null;
        _loginResponse = null;

        readCancellation?.Cancel();
        client?.Close();
        if (readTask is not null)
        {
            try
            {
                await readTask;
            }
            catch (IOException)
            {
            }
        }
        readCancellation?.Dispose();
        client?.Dispose();
        if (!string.Equals(Status, "Disconnected", StringComparison.Ordinal))
            SetStatus("Disconnected");
    }
}
