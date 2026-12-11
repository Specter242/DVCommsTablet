using System;
using System.Collections.Generic;
using System.Linq;
using CommsTablet.Core.Boards;

namespace CommsTablet.Check
{
    /// <summary>
    /// The station boards' engine-free logic (#224): the line's order, where a
    /// car stands, what it needs, and each station's tracks and incoming cars.
    /// </summary>
    internal static class BoardChecks
    {
        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo)
        {
            report = reportTo;
            Order();
            Tracks();
            Needs();
            Boards();
        }

        private static LineStation S(string id, double mp, string code = null) => new LineStation { Id = id, Name = id, Milepost = mp, Code = code };

        private static void Order()
        {
            // MurphyOps 0.6.0's areas as listed, with their billing mileposts.
            var listed = new[]
            {
                S("bryson", 255.42), S("whittier", 1086.51), S("ela", 657.54), S("connelly", 1370.36), S("wilmot", 1542.14), S("barkers", 1544.97),
                S("dillsboro", 1547.8), S("sylva", 1550), S("hemingway", -0.97), S("alarka-jct", -2.24), S("andrews", -32.4),
            };
            var order = string.Join(" ", StationBoards.Order(listed).Select(s => s.Id));
            check(order == "andrews alarka-jct hemingway bryson ela whittier connelly wilmot barkers dillsboro sylva",
                "the stations run west to east by MurphyOps' mileposts", order);
            var ties = string.Join(" ", StationBoards.Order(new[] { S("a", 1), S("b", 1), S("c", 0) }).Select(s => s.Id));
            check(ties == "c a b", "stations at one milepost keep MurphyOps' order", ties);
        }

        private static void Tracks()
        {
            check(StationBoards.StationCodeOf("[Y]_[BC]_[B-04-S]") == "BC", "a yard track's name gives its station's code");
            check(StationBoards.StationCodeOf("ind-bryson-freight-1") == null && StationBoards.StationCodeOf("[#] 12") == null && StationBoards.StationCodeOf(null) == null,
                "other names give none");
            check(StationBoards.ShortTrack("[Y]_[BC]_[B-04-S]") == "B-04-S" && StationBoards.ShortTrack("ind-x") == "ind-x", "a yard track is called by its own ID");
            var waybill = new Dictionary<string, string> { ["ind-bryson-freight-1"] = "bryson" };
            var codes = new Dictionary<string, string> { ["BC"] = "bryson", ["WH"] = "whittier" };
            check(StationBoards.StationOfTrack("ind-bryson-freight-1", waybill, codes) == "bryson"
                && StationBoards.StationOfTrack("[Y]_[WH]_[A-01-S]", waybill, codes) == "whittier"
                && StationBoards.StationOfTrack("[Y]_[ZZ]_[A-01-S]", waybill, codes) == null
                && StationBoards.StationOfTrack("main-1", waybill, codes) == null,
                "a car's station is its waybill track's, else its yard's");
        }

        private static void Needs()
        {
            LineCar C(string state, bool at = false, int train = -1, string dest = "bryson") => new LineCar { State = state, AtDestination = at, TrainIndex = train, DestStationId = dest };
            check(StationBoards.NeedOf(C("Open"), "bryson") == Need.PickUp, "a billed car away from its destination needs picking up");
            check(StationBoards.NeedOf(C("Open", true), "bryson") == Need.Spotting, "one standing at its destination is spotting");
            check(StationBoards.NeedOf(C("Servicing"), "bryson") == Need.AtWork, "one being serviced is at work");
            check(StationBoards.NeedOf(C("AwaitingPickup"), "whittier") == Need.Left, "one delivered to an interchange is left there");
            check(StationBoards.NeedOf(C("Open", train: 2), "bryson") == Need.SetOut, "in the train and billed here: set out");
            check(StationBoards.NeedOf(C("Open", train: 2), "ela") == Need.Through, "in the train and billed elsewhere: through");
            check(StationBoards.NeedOf(C(null), "bryson") == Need.NoBill && StationBoards.NeedOf(C(null, train: 1), "bryson") == Need.Through,
                "a car without a waybill has no bill, or rides through in the train");
        }

        private static void Boards()
        {
            var bryson = S("bryson", 255, "BC");
            var tracks = new List<LineTrack>
            {
                new LineTrack { Track = "ind-fr-1", Code = "BCF-FR1", Name = "Freight House", StationId = "bryson" },
                new LineTrack { Track = "ind-rh-4", Code = "BCR-A", Name = "Roundhouse", StationId = "bryson" },
                new LineTrack { Track = "ind-rh-4", Code = "BCR-B", Name = "Roundhouse", StationId = "bryson" },
                new LineTrack { Track = "ewh-1", Code = "EWH-IX", Name = "East Whittier", StationId = "whittier", Interchange = true },
            };
            var cars = new List<LineCar>
            {
                new LineCar { Mark = "A 2", State = "Open", DestStationId = "ela", Track = "ind-fr-1", Span = 50, StationId = "bryson" },
                new LineCar { Mark = "A 1", State = "Servicing", DestStationId = "bryson", Track = "ind-fr-1", Span = 20, StationId = "bryson" },
                new LineCar { Mark = "Y 1", State = "Open", DestStationId = "whittier", Track = "[Y]_[BC]_[B-04-S]", StationId = "bryson" },
                new LineCar { Mark = "T 1", State = "Open", DestStationId = "bryson", TrainIndex = 2, StationId = "bryson" },
                new LineCar { Mark = "T 0", State = "Open", DestStationId = "ela", TrainIndex = 1, StationId = "bryson" },
                new LineCar { Mark = "W 1", State = "Open", DestStationId = "bryson", Track = "ewh-1", StationId = "whittier" },
                new LineCar { Mark = "W 2", State = "AwaitingPickup", DestStationId = "whittier", Track = "ewh-1", StationId = "whittier" },
            };
            var b = StationBoards.Build(bryson, tracks, cars, "bryson");
            var lanes = string.Join(" | ", b.Lanes.Select(l => $"{l.Label}: {string.Join(",", l.Cars.Select(c => c.Mark))}"));
            check(lanes == "YOUR TRAIN: T 0,T 1 | BCF-FR1: A 1,A 2 | B-04-S: Y 1 | BCR-A / BCR-B: ",
                "a board: the train first, then tracks holding cars (waybill tracks, then yards'), then empty ones (a shared one once); cars in standing order", lanes);
            var twin = StationBoards.Build(bryson, new List<LineTrack>
            {
                new LineTrack { Track = "saw-1", Code = "WSM-SO12", Name = "Saw Mill", StationId = "bryson" },
                new LineTrack { Track = "saw-2", Code = "WSM-SO12", Name = "Saw Mill", StationId = "bryson" },
            }, new List<LineCar>(), null);
            check(twin.Lanes.Count == 2 && twin.Lanes[0].Sub == "Saw Mill · track 1" && twin.Lanes[1].Sub == "Saw Mill · track 2",
                "two tracks under one code are told apart", string.Join(", ", twin.Lanes.Select(l => l.Sub)));
            check(b.PickUps == 2 && b.SetOuts == 1 && b.AtWork == 1, "its counts: pick up, set out, at work", $"{b.PickUps} {b.SetOuts} {b.AtWork}");
            var incoming = string.Join(",", b.Incoming.Select(c => c.Mark));
            check(incoming == "T 1,W 1", "incoming: the train's cars billed here, then those elsewhere; not those already here", incoming);
            var away = StationBoards.Build(bryson, tracks, cars, "ela");
            check(away.Lanes.All(l => !l.Train) && away.SetOuts == 0, "with the train elsewhere, no train lane and nothing to set out");
            var w = StationBoards.Build(S("whittier", 1086, "WH"), tracks, cars, "bryson");
            check(w.Lanes.Count == 1 && w.Lanes[0].Label == "EWH-IX" && w.Lanes[0].Cars.Count == 2 && w.PickUps == 1 && w.Incoming.Count == 1,
                "an interchange's track with a car to pick up and one left there; a yard car billed there is incoming");
            var empty = StationBoards.Build(S("ela", 657), tracks, cars, null);
            check(empty.Lanes.Count == 0 && empty.Incoming.Count == 2, "a station with no tracks still lists the cars billed there", $"{empty.Incoming.Count}");
        }
    }
}
