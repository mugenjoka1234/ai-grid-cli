using System;
using System.Linq;
using AIGrid.Core.Model;
using Newtonsoft.Json.Linq;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// One move = one JSON line, hand-mapped per type (constructors take positional args, so
    /// reflection-based polymorphic JSON would be fragile). The canonical form is stable —
    /// Write(Parse(line)) == line — which keeps saved games diffable and testable. This is the
    /// single move serializer shared by the save-log (AIGrid.ConsoleClient.HotSeat.SaveLog) and,
    /// later, networking — do not fork a second codec.
    /// </summary>
    public static class MoveCodec
    {
        public static string Write(Move move)
        {
            var o = new JObject { ["p"] = move.PlayerId };
            switch (move)
            {
                case NominateMove m: o["t"] = "nominate"; o["tier"] = m.Tier; break;
                case BidMove m: o["t"] = "bid"; o["amount"] = m.Amount; break;
                case PassBidMove: o["t"] = "passbid"; break;
                case PassMove: o["t"] = "pass"; break;
                case ScrapMove m:
                    o["t"] = "scrap"; o["tier"] = m.TierToScrap;
                    o["xfer"] = new JArray(m.Transfers.Select(x => new JObject
                        { ["to"] = x.ToTier, ["res"] = x.Resource.ToString(), ["n"] = x.Count }));
                    break;
                case BuyResourceMove m:
                    o["t"] = "buy"; o["res"] = m.Resource.ToString(); o["n"] = m.Count;
                    o["to"] = m.ToFacilityTier;
                    break;
                case RearrangeMove m:
                    o["t"] = "move"; o["from"] = m.FromTier; o["to"] = m.ToTier;
                    o["res"] = m.Resource.ToString(); o["n"] = m.Count;
                    break;
                case EndTurnMove: o["t"] = "end"; break;
                case ConnectMove m: o["t"] = "connect"; o["region"] = m.RegionId; break;
                case ServeMove m:
                    o["t"] = "serve";
                    o["acts"] = new JArray(m.Activations.Select(a =>
                    {
                        var act = new JObject { ["tier"] = a.Tier };
                        if (a.Mix != null)
                            act["mix"] = new JObject(a.Mix.Select(kv =>
                                new JProperty(kv.Key.ToString(), kv.Value)));
                        return act;
                    }));
                    break;
                default:
                    throw new NotSupportedException($"MoveCodec cannot serialize {move.GetType().Name}.");
            }
            return o.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static Move Parse(string line)
        {
            var o = JObject.Parse(line);
            var p = (string)o["p"]!;
            return (string)o["t"]! switch
            {
                "nominate" => new NominateMove(p, (int)o["tier"]!),
                "bid" => new BidMove(p, (int)o["amount"]!),
                "passbid" => new PassBidMove(p),
                "pass" => new PassMove(p),
                "scrap" => new ScrapMove(p, (int)o["tier"]!, ((JArray)o["xfer"]!)
                    .Select(x => new ResourceTransfer((int)x["to"]!,
                        Enum.Parse<ResourceType>((string)x["res"]!), (int)x["n"]!))
                    .ToList()),
                "buy" => new BuyResourceMove(p, Enum.Parse<ResourceType>((string)o["res"]!),
                    (int)o["n"]!, (int)o["to"]!),
                "move" => new RearrangeMove(p, (int)o["from"]!, (int)o["to"]!,
                    Enum.Parse<ResourceType>((string)o["res"]!), (int)o["n"]!),
                "end" => new EndTurnMove(p),
                "connect" => new ConnectMove(p, (string)o["region"]!),
                "serve" => new ServeMove(p, ((JArray)o["acts"]!).Select(a =>
                    new FacilityActivation((int)a["tier"]!,
                        a["mix"] is JObject mix
                            ? mix.Properties().ToDictionary(
                                q => Enum.Parse<ResourceType>(q.Name), q => (int)q.Value!)
                            : null)).ToList()),
                var t => throw new NotSupportedException($"Unknown move type '{t}' in save log."),
            };
        }
    }
}
