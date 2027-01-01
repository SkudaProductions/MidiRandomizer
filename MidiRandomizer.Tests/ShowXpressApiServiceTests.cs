using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace MidiRandomizer.Tests;

public sealed class ShowXpressApiServiceTests
{
    [Fact]
    public async Task ConnectsWhenPasswordIsEmpty()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var server = Task.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };

            Assert.Equal("HELLO|SX Randomizer|", await reader.ReadLineAsync(timeout.Token));
            await writer.WriteLineAsync("HELLO");
            Assert.Null(await reader.ReadLineAsync(timeout.Token));
        });

        await using var service = new ShowXpressApiService();
        await service.ConnectAsync("127.0.0.1", port, "SX Randomizer", "");
        Assert.True(service.IsConnected);
        await service.DisconnectAsync();
        await server;
    }

    [Fact]
    public void ParsesButtonNamesAndTheirLivePages()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <buttons>
              <page name="head">
                <button index="0">Scene One</button>
                <button index="1">Scene Two</button>
              </page>
            </buttons>
            """;

        var buttons = ShowXpressApiService.ParseButtonList(xml);

        Assert.Equal(
            [new ShowXpressButton("head", "Scene One"), new ShowXpressButton("head", "Scene Two")],
            buttons);
    }

    [Fact]
    public async Task ConnectsRequestsButtonListAndPressesThenReleasesAButton()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var buttonPressed = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var server = Task.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };

            Assert.Equal("HELLO|SX Randomizer|secret", await reader.ReadLineAsync(timeout.Token));
            await writer.WriteLineAsync("HELLO");

            Assert.Equal("BUTTON_LIST", await reader.ReadLineAsync(timeout.Token));
            await writer.WriteLineAsync("BUTTON_LIST|");
            await writer.WriteLineAsync("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            await writer.WriteLineAsync("<buttons>");
            await writer.WriteLineAsync("<page name=\"head\"><button index=\"0\">Scene One</button></page>");
            await writer.WriteLineAsync("<page name=\"front\"><button index=\"0\">Scene Two</button></page>");
            await writer.WriteLineAsync("</buttons>");

            Assert.Equal("BUTTON_PRESS|Scene One", await reader.ReadLineAsync(timeout.Token));
            Assert.Equal("BUTTON_RELEASE|Scene One", await reader.ReadLineAsync(timeout.Token));
            await writer.WriteLineAsync("BUTTON_PRESS|Scene One");
            await writer.WriteLineAsync("BUTTON_PRESS|Trigger");
        });

        await using var service = new ShowXpressApiService();
        service.ButtonPressed += name => buttonPressed.TrySetResult(name);
        await service.ConnectAsync("127.0.0.1", port, "SX Randomizer", "secret");

        var buttons = await service.RequestButtonListAsync();
        Assert.Equal(2, service.AvailableButtons.Count);
        Assert.Equal(["head", "front"], service.AvailablePages);
        Assert.Equal(["showxpress:Scene One"], service.GetButtonMessageKeysForPage("head"));
        Assert.Empty(service.GetButtonMessageKeysForPage("missing"));
        await service.PressAndReleaseButtonAsync("Scene One");

        Assert.Equal(
            [
                new ShowXpressButton("head", "Scene One"),
                new ShowXpressButton("front", "Scene Two")
            ],
            buttons);
        Assert.Equal("Trigger", await buttonPressed.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await server;
    }
}
