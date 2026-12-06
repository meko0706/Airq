using System.Text.Json;
using AirQLive.Core.Research;

internal static class LearnedRoomTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 24, 8, 0, 0, TimeSpan.FromHours(2));
        static double[] Quiet() => [700, 3, 4, 100, 22, 45];
        var quietRows = Enumerable.Range(0, 120).Select(index => new RoomReference(start.AddMinutes(index), Quiet())).ToArray();
        var model = LearnedRoomModel.Fit(quietRows);
        var plateau = Quiet();
        plateau[0] = 1200;
        check(model.Distance(Quiet()) == 0 && model.Distance(plateau) > 30,
            "Gelerntes Raummodell erkennt einen neuen CO₂-Dauerzustand nach konstantem Training");
        var newVoc = Quiet();
        newVoc[3] = 350;
        check(model.Distance(newVoc) > model.Distance(Quiet()) && model.Center.SequenceEqual(Quiet()),
            "Ein im Training konstanter Sensor bleibt für neue VOC-Werte empfindlich");

        var restored = JsonSerializer.Deserialize<LearnedRoomModel>(JsonSerializer.Serialize(model))!;
        restored.Validate();
        check(restored.Distance(plateau) == model.Distance(plateau) && restored.Closest(plateau).Time == start,
            "Gespeichertes Raummodell liefert nach Wiederherstellung denselben Abstand und echten Bezugspunkt");

        var varying = Enumerable.Range(0, 40).Select(index => new RoomReference(start.AddMinutes(index),
            [600 + 10d * index, 1 + index, 2 + 2d * index, 80 + 5d * index, 20 + 0.1 * index, 40 + index])).ToArray();
        var original = LearnedRoomModel.Fit(varying);
        var scaled = LearnedRoomModel.Fit(varying.Select(row => new RoomReference(row.Time,
            row.Values.Select(value => value * 100).ToArray())).ToArray());
        double[] query = [1000, 15, 30, 145, 24, 60];
        check(Math.Abs(original.Distance(query) - scaled.Distance(query.Select(value => value * 100).ToArray())) < 1e-10,
            "Gelernte Skalierung macht die Entfernung unabhängig von Sensoreinheiten oberhalb der Messauflösung");

        var pair = LearnedRoomModel.Fit([
            new(start, Quiet()), new(start.AddMinutes(1), [710, 3, 4, 100, 22, 45])]);
        var expectedPair = (10 / pair.Scale[0] / Math.Sqrt(6)) / 2;
        check(Math.Abs(pair.Distance(Quiet()) - expectedPair) < 1e-12,
            "Bei weniger als fünf Referenzen werden genau die vorhandenen Nachbarn gemittelt");

        var large = Enumerable.Range(0, 2000).Select(index => new RoomReference(start.AddMinutes(index),
            [600 + index, 3, 4, 100, 22, 45])).ToArray();
        var capped = LearnedRoomModel.Fit(large);
        var reordered = LearnedRoomModel.Fit(large.Reverse().ToArray());
        check(capped.ReferenceCount == 512 && capped.References[0].Time == large[0].Time &&
            capped.References[^1].Time == large[^1].Time &&
            capped.References.Select(row => row.Time).SequenceEqual(reordered.References.Select(row => row.Time)),
            "Trainingsreferenzen sind begrenzt, reproduzierbar und schließen Anfang sowie Ende ein");

        var originalScore = model.Distance(plateau);
        quietRows[0].Values[0] = 9999;
        model.Center[0] = 9999;
        model.Scale[0] = 9999;
        model.References[0].Values[0] = 9999;
        model.Closest(Quiet()).Values[0] = 9999;
        check(model.Distance(plateau) == originalScore && model.Center[0] == 700 && model.References[0].Values[0] == 700,
            "Trainingsdaten und herausgegebene Referenzen können das gelernte Modell nicht nachträglich verändern");

        bool Rejects(Action action)
        {
            try { action(); return false; }
            catch (ArgumentException) { return true; }
        }
        check(Rejects(() => LearnedRoomModel.Fit([])) &&
            Rejects(() => LearnedRoomModel.Fit([new(start, Quiet())])) &&
            Rejects(() => LearnedRoomModel.Fit([new(start, [1, 2]), new(start.AddMinutes(1), Quiet())])) &&
            Rejects(() => model.Distance([700, 3, 4, double.NaN, 22, 45])) &&
            Rejects(() => model.Closest([700, 3, 4, double.PositiveInfinity, 22, 45])),
            "Fehlende, unvollständige und nicht endliche Trainings- oder Abfragewerte werden abgewiesen");
        check(Rejects(() => new LearnedRoomModel(Quiet(), [1, 1, 1, 0, 1, 1], model.References)) &&
            Rejects(() => new LearnedRoomModel(Quiet(), [1, 1, 1, 1, 1, 1], [new(start, Quiet())])) &&
            Rejects(() => new LearnedRoomModel(Quiet(), [1, 1, 1, 1, 1, 1],
                [new(start, Quiet()), new(start.AddMinutes(1), [1, 2])])),
            "Ungültige gespeicherte Maßstäbe und Referenzen werden beim Wiederherstellen abgewiesen");

        var allFive = Enumerable.Range(0, 6).Select(index => new RoomReference(start.AddMinutes(index),
            [700 + (index == 5 ? 10000 : 0), 3, 4, 100, 22, 45])).ToArray();
        check(LearnedRoomModel.Fit(allFive).Distance(Quiet()) == 0,
            "Ein entfernter sechster Trainingspunkt verdrängt keinen der fünf passenden Nachbarn");
        check(original.Closest(varying[20].Values).Time == varying[20].Time &&
            original.Closest(varying[20].Values).Values.SequenceEqual(varying[20].Values),
            "Die Erklärung verweist auf eine tatsächlich gespeicherte Trainingsminute");
        var extreme = LearnedRoomModel.Fit(Enumerable.Range(0, 3)
            .Select(index => new RoomReference(start.AddMinutes(index), new double[6])).ToArray());
        check(double.IsFinite(extreme.Distance(Enumerable.Repeat(double.MaxValue, 6).ToArray())),
            "Auch extreme endliche Eingaben erzeugen keine unendliche oder ungültige Modellantwort");
    }
}
