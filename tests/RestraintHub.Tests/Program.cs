using System;
using System.Collections.Generic;
using RestraintHub.Logic;

namespace RestraintHub.Tests
{
    internal static class Program
    {
        private static int _passed, _failed;

        private static void Check(bool ok, string name)
        {
            if (ok) { _passed++; Console.WriteLine("  PASS  " + name); }
            else { _failed++; Console.WriteLine("  FAIL  " + name); }
        }

        private static int Main()
        {
            BlockTests();
            ConflictTests();
            ListTests();
            TapTests();
            LockTests();
            KeyLockTests();
            PlacementTests();
            ArousalTests();
            KeySpecTests();
            ConfigNoteTests();
            Console.WriteLine(_passed + " passed, " + _failed + " failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void BlockTests()
        {
            var yoke = Blocks.Running | Blocks.HandActions | Blocks.PoseSkills | Blocks.Pee;
            Check(Rules.Effective(yoke, true) == yoke, "blocking on: everything the restraint forbids");
            Check(Rules.Effective(yoke, false) == Blocks.Running, "blocking off: animations allowed, running still blocked");
            Check(Rules.Effective(Blocks.Moving | Blocks.Crouching, false) == (Blocks.Moving | Blocks.Crouching), "blocking off: moving, crouching stay");
        }

        private static void ConflictTests()
        {
            var worn = new List<(string, BodyParts)> { ("Spreader Bar", BodyParts.Legs), ("handcuffs", BodyParts.Arms) };
            Check(Rules.Conflict(BodyParts.Neck | BodyParts.Arms, worn) is { } c1 && c1.Label == "handcuffs" && c1.Shared == BodyParts.Arms,
                  "conflict: yoke vs handcuffs -> arms");
            var wall = BodyParts.Neck | BodyParts.Arms | BodyParts.Legs | BodyParts.Spot;
            Check(Rules.Conflict(wall, worn) is { } c2 && c2.Label == "Spreader Bar" && c2.Shared == BodyParts.Legs, "conflict: wall vs spreader bar -> legs (first worn)");
            Check(Rules.Conflict(BodyParts.Neck, new List<(string, BodyParts)> { ("Spreader Bar", BodyParts.Legs) }) == null, "conflict: none for other parts");
            Check(Rules.Describe(BodyParts.Arms) == "her arms" && Rules.Describe(BodyParts.Neck | BodyParts.Arms) == "her neck and arms"
                  && Rules.Describe(BodyParts.Neck | BodyParts.Arms | BodyParts.Legs) == "her neck, arms, legs", "describe: parts in words");
            Check(Rules.Describe(BodyParts.Legs | BodyParts.Spot) == "her legs and her in place", "describe: held in place");
        }

        private static void ListTests()
        {
            var l = new WornList();
            Check(!l.Update(new string[0]) && l.Selected == null, "list: empty");
            Check(l.Update(new[] { "Bar" }) && l.Selected == "Bar", "list: first worn is selected");
            l.Update(new[] { "Bar", "Yoke" });
            Check(l.Selected == "Yoke" && l.Items.Count == 2 && l.Items[1] == "Yoke", "list: newly worn is selected, appended");
            Check(!l.Update(new[] { "Yoke", "Bar" }), "list: same set in another order -> no change");
            Check(l.Next() == "Bar" && l.Next() == "Yoke", "list: next wraps");
            l.Update(new[] { "Bar", "Yoke", "(handcuffs)" });
            Check(l.Selected == "(handcuffs)", "list: handcuffs put on -> selected");
            l.Select("Bar");
            l.Update(new[] { "Yoke", "(handcuffs)" });
            Check(l.Selected == "Yoke" && l.Items[0] == "Yoke", "list: selected one comes off -> the next one");
            l.Select("(handcuffs)");
            l.Update(new[] { "Yoke" });
            Check(l.Selected == "Yoke", "list: last one comes off -> the one before");
            l.Update(new string[0]);
            Check(l.Selected == null && l.Items.Count == 0, "list: all off -> nothing selected");
            Check(!l.Select("Yoke"), "list: cannot select what is not worn");
            l.Update(new[] { "A", "B" });
            Check(l.Selected == "B", "list: two at once -> the later one in the given order is selected");
        }

        private static void TapTests()
        {
            var k = new TapOrHold();
            bool tap = false;
            for (int f = 0; f < 6; f++) tap |= k.Update(true, 1f / 60f);
            tap |= k.Update(false, 1f / 60f);
            Check(tap, "F tapped 0.1 s: a tap");
            bool held = false;
            tap = false;
            for (int f = 0; f < 40; f++) { tap |= k.Update(true, 1f / 60f); held |= k.Holding; }
            Check(held && !tap, "F held 0.67 s: holding (the struggle), no tap yet");
            Check(!k.Update(false, 1f / 60f) && !k.Holding, "released after a hold: no tap");
            k.Update(true, 1f / 60f);
            k.Cancel();
            Check(!k.Update(false, 1f / 60f), "a press cancelled (menu opened) is no tap");
        }

        private static void LockTests()
        {
            var k = new TapOrHold();
            for (int f = 0; f < 180; f++) k.Update(true, 1f / 60f);
            Check(Math.Abs(k.HeldFor - 179f / 60f) < 1e-3f && k.Holding, "V held 3 s: HeldFor counts (escape)");
            k.Update(false, 1f / 60f);
            Check(k.HeldFor == 0f, "released: HeldFor 0");

            var locks = new MissionLocks();
            var worn = new HashSet<string>();
            var running = new HashSet<string> { "Hunt", "Other" };
            var endedThreads = new HashSet<object>();
            List<(MissionLock Lock, LockAction Action, string Why)> Tick(float dt, bool clock = true) =>
                locks.Tick(dt, clock, id => worn.Contains(id), l => endedThreads.Contains(l.Thread), p => running.Contains(p));

            object t1 = new object();
            var l1 = locks.Take("Yoke", "Hunt", t1, false, 10f, null, false);
            Check(l1.Owner == "Hunt" && !l1.Struggle && l1.Remaining == 10f && l1.OnEnd == LockEnd.Thread && !l1.Seen, "take: options, defaults");
            Check(locks.Refuses("Yoke", "Hunt") == null && locks.Refuses("Yoke", "Other") != null && locks.Refuses("Bar", "Other") == null,
                  "owner: only the owning mission may change it; unowned free");
            Check(Tick(1f).Count == 0 && l1.Remaining == 10f, "not yet worn: waits, timer does not run");
            worn.Add("Yoke");
            Check(Tick(1f).Count == 0 && l1.Seen && l1.Remaining == 9f, "worn: seen, timer runs");
            Check(Tick(5f, false).Count == 0 && l1.Remaining == 9f, "paused / menu: timer stops");
            locks.Take("Yoke", "Hunt", null, null, null, LockEnd.Mission, true);
            Check(!l1.Struggle && l1.Remaining == 9f && l1.OnEnd == LockEnd.Mission && l1.Thread == t1, "update: unset options keep their values");
            var r = Tick(9.5f);
            Check(r.Count == 1 && r[0].Action == LockAction.TakeOff && r[0].Why == "timer" && locks.Get("Yoke") == null, "timer ends: take off");

            locks.Take("Bar", "Hunt", t1, null, null, null, true);
            worn.Add("Bar");
            endedThreads.Add(t1);
            r = Tick(0.1f);
            Check(r.Count == 1 && r[0].Action == LockAction.TakeOff && r[0].Why == "thread ended", "thread ends (default onEnd): take off");

            object t2 = new object();
            locks.Take("Bar", "Hunt", t2, null, null, LockEnd.Mission, true);
            endedThreads.Add(t2);
            Check(Tick(0.1f).Count == 0, "onEnd mission: the thread ending does not matter");
            running.Remove("Hunt");
            r = Tick(0.1f);
            Check(r.Count == 1 && r[0].Action == LockAction.TakeOff && r[0].Why == "mission ended", "onEnd mission: mission stops -> take off");

            locks.Take("Bar", "Other", t2, false, 0f, LockEnd.Keep, true);
            Check(Tick(0.1f).Count == 0, "onEnd keep: thread end ignored");
            running.Remove("Other");
            r = Tick(0.1f);
            Check(r.Count == 1 && r[0].Action == LockAction.Forget && worn.Contains("Bar"), "onEnd keep: mission stops -> let go, stays on");

            running.Add("Hunt");
            locks.Take("Bar", "Hunt", null, null, null, LockEnd.Mission, true);
            worn.Remove("Bar");
            r = Tick(0.1f);
            Check(r.Count == 1 && r[0].Action == LockAction.Forget && r[0].Why == "came off", "came off (struggle / escape): forgotten");
            locks.Take("Bar", "Hunt", null, null, null, null, false);
            Tick(3f);
            r = Tick(3f);
            Check(r.Count == 1 && r[0].Why == "never went on", "never went on within the timeout: forgotten");

            worn.Add("Yoke");
            locks.Take("Yoke", "Hunt\tx", t1, false, 61.5f, LockEnd.Keep, true);
            locks.Take("Bar", "Other", null, true, 0f, null, false);
            string saved = locks.Serialize();
            var back = new MissionLocks();
            back.Restore(saved + "\nbroken line\nX\tY\t1\tnan\tthread\nZ\tY\t1\t3\tforever");
            var y = back.Get("Yoke");
            Check(back.Count == 2 && y != null && y.Owner == "Hunt x" && !y.Struggle && Math.Abs(y.Remaining - 61.5f) < 1e-3f && y.OnEnd == LockEnd.Keep
                  && y.Thread == null && !y.Seen && back.Get("Bar").Struggle, "save: round trip (tab in a name cleaned), bad lines skipped");
            back.Restore("");
            Check(back.Count == 0, "save: empty -> no locks");
            Check(MissionLock.TryParseEnd(" Mission ", out var e1) && e1 == LockEnd.Mission && !MissionLock.TryParseEnd("later", out _), "onEnd names");
        }


        private static void KeyLockTests()
        {
            var k = new KeyLocks();
            Check(k.Toggle("Yoke", false, true, false) == LockResult.NotLockable && !k.IsLocked("Yoke"), "key locks: not worn -> not locked");
            Check(k.Toggle("Yoke", true, false, true) == LockResult.NotLockable, "key locks: not lockable -> not locked");
            Check(k.Toggle("Yoke", true, true, false) == LockResult.Locked && k.IsLocked("Yoke"), "key locks: locking needs no key");
            Check(k.Toggle("Yoke", true, true, false) == LockResult.NoKey && k.IsLocked("Yoke"), "key locks: no key -> stays locked");
            Check(k.Toggle("Yoke", true, true, true) == LockResult.Unlocked && !k.IsLocked("Yoke"), "key locks: the key opens it");
            k.Toggle("Yoke", true, true, false);
            k.Toggle("Binders", true, true, false);
            var dropped = k.Tick(0.1f, id => id == "Binders");
            Check(dropped.Count == 1 && dropped[0] == "Yoke" && k.IsLocked("Binders"), "key locks: dropped when it comes off");
            k.Toggle("Yoke", true, true, false);
            var back = new KeyLocks();
            back.Restore(k.Serialize());
            Check(back.Count == 2 && back.IsLocked("Yoke") && back.IsLocked("Binders"), "key locks: saved and read back");
            Check(back.Tick(1f, id => false).Count == 0 && back.Count == 2, "key locks: after a load they wait to be seen worn");
            Check(back.Tick(1f, id => id == "Yoke").Count == 0, "key locks: seen worn");
            var late = back.Tick(KeyLocks.SeenTimeout, id => false);
            Check(late.Count == 2 && back.Count == 0, "key locks: seen one dropped at once, the never seen one after the timeout");
            back.Restore("");
            Check(back.Count == 0, "key locks: empty save -> none");
        }

        private static void ConfigNoteTests()
        {
            Check(ConfigNotes.AppliesLater("Room inside the collar. Applies the next time she is hogtied.")
                  && ConfigNotes.AppliesLater("Needs a RESTART of the game.") && !ConfigNotes.AppliesLater("Brightness of the device.")
                  && !ConfigNotes.AppliesLater(null), "config: 'next time' / 'restart' marked, others not");
            Check(ConfigNotes.Title("Pose", "ArchDegrees", "Applies the next time she is hogtied.") == "Pose: ArchDegrees *"
                  && ConfigNotes.Title("", "Width", "cm") == "Width", "config: row titles");
        }

        private static void KeySpecTests()
        {
            var e = KeySpec.Parse("+, =, NumpadPlus");
            Check(e.Count == 3 && e[0].IsCharacter && e[0].Text == "+" && e[1].IsCharacter && !e[2].IsCharacter && e[2].Text == "NumpadPlus",
                  "keys: characters and key names");
            Check(KeySpec.Parse("U").Count == 1 && KeySpec.Parse("U")[0].IsCharacter, "keys: a single letter is a character (the key labelled U)");
            Check(KeySpec.Parse(" Backquote ").Count == 1 && !KeySpec.Parse("Backquote")[0].IsCharacter, "keys: a key name, trimmed");
            Check(KeySpec.Parse("").Count == 0 && KeySpec.Parse(" , ,").Count == 0 && KeySpec.Parse(null).Count == 0, "keys: empty entries dropped");
            Check(KeySpec.SameLabel("U", "u") && KeySpec.SameLabel("+", "+") && !KeySpec.SameLabel("+", "=") && !KeySpec.SameLabel("ß", "SS"),
                  "keys: labels match (letters ignore case)");
            Check(KeySpec.Short("-, NumpadMinus") == "-" && KeySpec.Short("") == "(none)", "keys: short text for messages");
        }

        private static void ArousalTests()
        {
            bool Near(float a, float b) => Math.Abs(a - b) < 1e-5f;
            Check(Near(ArousalSources.Next(0.5f, 0.02f, 0.5f, 0f, 1f), 0.51f), "arousal: rate x dt added");
            Check(Near(ArousalSources.Next(0.5f, 0.02f, 0.5f, 0.1f, 2f), 0.72f), "arousal: pulses added, all scaled");
            Check(ArousalSources.Next(0.99f, 1f, 1f, 0.5f, 1f) == 1f && ArousalSources.Next(0.3f, -1f, 1f, -1f, 1f) == 0.3f, "arousal: capped at 1, negatives ignored");
            Check(ArousalSources.Next(0.3f, 0.5f, 1f, 0.5f, 0f) == 0.3f && ArousalSources.Next(float.NaN, 0f, 0f, 0f, 1f) == 0f, "arousal: scale 0 adds nothing; NaN -> 0");
            var s = new ArousalSources();
            s.Pulse(0.1f); s.Pulse(0.05f); s.Pulse(-1f); s.Pulse(float.NaN);
            Check(Near(s.TakePulses(), 0.15f) && s.TakePulses() == 0f, "arousal: pulses add up once, bad ones ignored");
        }

        private static void PlacementTests()
        {
            var s = new PlacementStore();
            var a = s.Add("Hogtie", "Apart", new[] { 1.25f, 0f, -2.5f }, new[] { 0f, 0.7071068f, 0f, 0.7071068f }, "");
            s.Add("WallRestraint", "Park", new[] { -10.5f, 0.02f, 3f }, new[] { 0f, 0f, 0f, 1f }, "height=42.5\tline\nbreak %");
            s.Add("Hogtie", "Park", new[] { 0f, 0f, 0f }, new[] { 0f, 0f, 0f, 1f }, null);
            Check(s.Count("Hogtie", "Apart") == 1 && s.Count("Hogtie", "Park") == 1 && s.On("Park").Count == 2, "placements: counted per map");
            string text = s.Serialize();
            var r = new PlacementStore();
            Check(r.Restore(text) == 3, "placements: all three read back");
            var w = r.On("Park")[0];
            Check(w.Kind == "WallRestraint" && w.Data == "height=42.5\tline\nbreak %" && w.Position[0] == -10.5f && w.Position[1] == 0.02f,
                  "placements: data with tab, newline and % survives; floats exact");
            Check(r.All[0].Rotation[1] == 0.7071068f && r.All[0].Rotation[3] == 0.7071068f, "placements: rotation exact");
            Check(r.All[2].Data == "", "placements: null data -> empty");
            Check(s.Remove(a) && s.Count("Hogtie", "Apart") == 0 && s.All.Count == 2, "placements: removed");
            Check(r.Restore("") == 0 && r.All.Count == 0, "placements: empty save -> none");
            Check(r.Restore("Hogtie\tApart\t1 2\t0 0 0 1\t\nbad\nHogtie\tApart\t1 2 NaN\t0 0 0 1\t\nHogtie\tApart\t1 2 3\t0 0 0 1\t%zz\nHogtie\t\t1 2 3\t0 0 0 1\t\nYoke\tPark\t1 2 3\t0 0 0 1\tok") == 2
                  && r.All[0].Data == "%zz" && r.All[1].Kind == "Yoke", "placements: broken lines skipped (short vector, NaN, no map); a bad escape kept as text");
        }
    }
}
