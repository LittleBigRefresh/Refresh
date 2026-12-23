using Bunkum.Core.Storage;
using Bunkum.Protocols.Http.Direct;
using NotEnoughLogs;
using NotEnoughLogs.Behaviour;
using RefreshTests.GameServer.Time;

namespace RefreshTests.GameServer.GameServer;

[Parallelizable]
[CancelAfter(2000)]
public class GameServerTest
{
    public static readonly Logger Logger = new(new()
        {
            Behaviour = new DirectLoggingBehaviour(),
            MaxLevel = LogLevel.Trace,
        });
    
    // ReSharper disable once MemberCanBeMadeStatic.Global
    protected TestContext GetServer(bool startServer = true, IDataStore? dataStore = null)
    {
        DirectHttpListener listener = new(Logger);
        HttpClient client = listener.GetClient();
        MockDateTimeProvider time = new();

        TestGameDatabaseProvider provider = new(Logger, time);

        Lazy<TestRefreshGameServer> gameServer = new(() =>
        {
            TestRefreshGameServer gameServer = new(listener, () => provider, dataStore);
            gameServer.Start();

            return gameServer;
        });

        if (startServer) _ = gameServer.Value;
        else
        {
            provider.Initialize();
            provider.Warmup();
        }

        return new TestContext(gameServer, provider, client, listener, time);
    }
}