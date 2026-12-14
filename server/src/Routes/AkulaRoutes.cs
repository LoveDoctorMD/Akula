using System.Text.Json.Serialization;
using Akula.Server.Services;
using SPTarkov.Server.Core.DI.Routing;

namespace Akula.Server.Routes;

public record StateRequest : IRequestData
{
    [JsonPropertyName("inRaid")] public bool InRaid { get; set; }

    /// <summary>Looted cards the client wants balances for: item id to template.</summary>
    [JsonPropertyName("cards")] public Dictionary<string, string>? Cards { get; set; }
}

/// <summary>Client queries: the ledger state, and the ATM swipe.</summary>
[Injectable]
public sealed class AkulaStaticRouter(JsonUtil jsonUtil, HttpResponseUtil http) : StaticRouter(jsonUtil, new List<RouteAction>
{
    new RouteAction<StateRequest>("/akula/state", async (_, info, sessionId, _, _) =>
    {
        var service = AkulaService.Instance;
        var state = service?.GetState(sessionId, info.InRaid, info.Cards) ?? new AkulaStateResponse { Enabled = false };
        return await new ValueTask<string>(http.NoBody(state));
    }),
    new RouteAction<SwipeRequest>("/akula/swipe", async (_, info, sessionId, _, _) =>
    {
        var service = AkulaService.Instance;
        var result = service?.Swipe(sessionId, info) ?? new SwipeResponse { Result = "offline" };
        if (service != null && result.Moved > 0)
        {
            await service.Save(sessionId);
        }

        return http.NoBody(result);
    }),
    new RouteAction<RepairRequest>("/akula/repair", async (_, info, sessionId, _, _) =>
    {
        var service = AkulaService.Instance;
        var result = service?.Repair(sessionId, info) ?? new RepairResponse { Result = "offline" };
        if (service != null && result.Result == "ok")
        {
            await service.Save(sessionId);
        }

        return http.NoBody(result);
    }),
    new RouteAction<AtmPowerRequest>("/akula/atmpower", async (_, info, _, _, _) =>
    {
        var result = AkulaService.Instance?.AtmPower(info.Location, info.Raid) ?? new AtmPowerResponse();
        return await new ValueTask<string>(http.NoBody(result));
    }),
    new RouteAction<AtmSyncRequest>("/akula/atmsync", async (_, info, sessionId, _, _) =>
    {
        var result = AkulaService.Instance?.AtmSync(sessionId, info) ?? new AtmSyncResponse();
        return await new ValueTask<string>(http.NoBody(result));
    })
});

/// <summary>Trader-screen actions, sent through the normal items/moving pipeline so the stash and standing update natively.</summary>
[Injectable]
public sealed class AkulaItemEventRouter() : ItemEventRouter(new List<ItemRouteAction>
{
    new ItemRouteAction<AkulaAmountRequest>("AkulaLaunder", (_, pmc, body, sessionId, output, _) =>
        ValueTask.FromResult(AkulaService.Instance!.Launder(pmc, body.Amount, sessionId, output))),
    new ItemRouteAction<AkulaAmountRequest>("AkulaBorrow", (_, pmc, body, sessionId, output, _) =>
        ValueTask.FromResult(AkulaService.Instance!.Borrow(pmc, body.Amount, sessionId, output))),
    new ItemRouteAction<AkulaAmountRequest>("AkulaRepay", (_, pmc, body, sessionId, output, _) =>
        ValueTask.FromResult(AkulaService.Instance!.Repay(pmc, body.Amount, sessionId, output)))
});
