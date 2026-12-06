using AirQLive.Core.Research;

internal static class ForestValidationTests
{
    public static void Run(Action<bool, string> check)
    {
        static bool Rejects<T>(Action action) where T : Exception
        {
            try { action(); return false; }
            catch (T) { return true; }
        }

        var forest = new IsolationForest();
        check(Rejects<InvalidOperationException>(() => forest.Score([1, 2])),
            "Untrainiertes Modell erzeugt keinen scheinbar gültigen KI-Wert");
        check(Rejects<ArgumentException>(() => forest.Fit([[], []])) &&
            Rejects<ArgumentException>(() => forest.Fit([[1, 2], [3]])) &&
            Rejects<ArgumentException>(() => forest.Fit([[1, 2], [double.NaN, 3]])),
            "Leere, unterschiedlich breite oder ungültige Trainingsmuster werden abgewiesen");
        var training = Enumerable.Range(0, 64).Select(i => new[] { Math.Sin(i * 0.2), 7.0 }).ToArray();
        forest.Fit(training);
        var probe = new[] { 0.3, 7.0 };
        var score = forest.Score(probe);
        check(Rejects<ArgumentException>(() => forest.Score([1])) &&
            Rejects<ArgumentException>(() => forest.Score([1, 2, 3])) &&
            Rejects<ArgumentException>(() => forest.Score([double.PositiveInfinity, 7])),
            "Modell verlangt vollständige endliche Werte im trainierten Merkmalsformat");
        var restored = IsolationForest.Restore(forest.SampleSize, forest.Trees, 2);
        check(restored.FeatureCount == 2 && restored.Score(probe) == score &&
            Rejects<ArgumentException>(() => restored.Score([1])),
            "Gespeichertes Merkmalsformat bleibt beim Laden erhalten und liefert denselben KI-Wert");
        var legacy = IsolationForest.Restore(forest.SampleSize, forest.Trees);
        check(legacy.Score(probe) == score,
            "Altes Modell ohne Merkmalsformat akzeptiert auch nie aufgeteilte konstante Zusatzmerkmale");
        var snapshots = forest.Trees.ToList();
        snapshots[0] = snapshots[0] with { Split = double.NaN };
        check(Rejects<InvalidDataException>(() => IsolationForest.Restore(forest.SampleSize, snapshots, 2)),
            "Beschädigte Modellschwellen werden erkannt statt als KI-Ergebnis verwendet");
        snapshots = forest.Trees.ToList();
        snapshots[0] = snapshots[0] with { Left = null };
        check(Rejects<InvalidDataException>(() => IsolationForest.Restore(forest.SampleSize, snapshots, 2)),
            "Unvollständiger gespeicherter Entscheidungsbaum wird sicher abgewiesen");
        snapshots = forest.Trees.ToList();
        snapshots[0] = snapshots[0] with { Feature = 2 };
        check(Rejects<InvalidDataException>(() => IsolationForest.Restore(forest.SampleSize, snapshots, 2)),
            "Unbekanntes Modellmerkmal löst einen verständlichen Ladefehler aus");
        snapshots = forest.Trees.ToList();
        snapshots[0] = snapshots[0] with { Size = forest.SampleSize - 1 };
        check(Rejects<InvalidDataException>(() => IsolationForest.Restore(forest.SampleSize, snapshots, 2)) &&
            Rejects<InvalidDataException>(() => IsolationForest.Restore(129, forest.Trees, 2)),
            "Ungültige gespeicherte Stichprobengrössen werden nicht still übernommen");
        var deep = new IsolationForest.Node(1);
        for (var i = 2; i <= 64; i++) deep = new(i, 0, 0, new(1), deep);
        snapshots = Enumerable.Repeat(deep, 100).ToList();
        check(Rejects<InvalidDataException>(() => IsolationForest.Restore(64, snapshots, 2)),
            "Unzulässig tiefer Modellbaum wird vor der Auswertung zurückgewiesen");
        var extreme = new IsolationForest();
        extreme.Fit([[-1e308], [1e308], [0], [1]]);
        var extremeRestored = IsolationForest.Restore(extreme.SampleSize, extreme.Trees, 1);
        check(double.IsFinite(extremeRestored.Score([0])),
            "Auch grosse endliche Trainingswerte erzeugen keine unendlichen Baumschwellen");
        var repeat = new IsolationForest();
        repeat.Fit(training);
        check(repeat.Score(probe) == score && forest.Score(probe) == score,
            "Wiederholtes lokales Lernen mit denselben Daten bleibt reproduzierbar");
    }
}
