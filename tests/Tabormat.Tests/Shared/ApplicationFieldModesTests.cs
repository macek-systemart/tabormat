using Tabormat.Shared;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;

namespace Tabormat.Tests.Shared;

/// <summary>The catalog of the built-in fields and how the settings of an event resolve and change (the modes an event has, the birth number in two places, sections).</summary>
[TestFixture]
public class ApplicationFieldModesTests
{
    private static IEnumerable<string> FreeKeys() => ApplicationFieldCatalog.All.Where(f => !f.IsLocked).Select(f => f.Key);

    private static IEnumerable<string> LockedKeys() => ApplicationFieldCatalog.All.Where(f => f.IsLocked).Select(f => f.Key);

    private static ApplicationFieldModes Resolve(bool requireBirthNumber = true, params (string Key, ApplicationFieldMode Mode)[] stored) =>
        ApplicationFieldModes.Resolve(stored.ToDictionary(s => s.Key, s => s.Mode.ToString()), requireBirthNumber);

    // The keys are stored with the events and stand in the API: a renamed one would silently lose the settings of every event.
    [Test]
    public void TheKeys_AreStable()
    {
        Assert.That(ApplicationFieldCatalog.All.Select(f => f.Key), Is.EqualTo(new[]
        {
            "account.email", "child.firstName", "child.lastName", "child.dateOfBirth", "child.gender", "child.nationality", "child.birthNumber", "child.insurance",
            "child.healthRestrictions", "guardian1", "guardian1.name", "guardian1.relationship", "guardian1.phone", "guardian1.address", "guardian2", "guardian2.phone",
            "guardian2.email", "guardian2.address", "parentNote",
        }));
    }

    [Test]
    public void OnlyTheNameOfTheChildAndTheEmailOfTheAccount_AreLocked()
    {
        Assert.That(LockedKeys(), Is.EquivalentTo(new[] { "account.email", "child.firstName", "child.lastName" }));
        Assert.That(ApplicationFieldCatalog.All.Where(f => f.IsLocked).SelectMany(f => f.AllowedModes), Is.All.EqualTo(Required));
        Assert.That(ApplicationFieldCatalog.All.Where(f => !f.IsLocked).Select(f => f.AllowedModes), Is.All.EqualTo(new[] { Hidden, Optional, Required }));
    }

    // What a parent had to fill in at 1.0.0, in the wizard or on the server. An event without settings must not stop asking for any of it.
    [Test]
    public void WithoutSettings_TheEventAsksForWhatItAlwaysAskedFor()
    {
        var modes = ApplicationFieldModes.Resolve(null, requireBirthNumber: true);

        Assert.That(modes.ToDictionary().Where(m => m.Value == Required).Select(m => m.Key), Is.EquivalentTo(new[]
        {
            "account.email", "child.firstName", "child.lastName", "child.dateOfBirth", "child.gender", "child.nationality", "child.birthNumber", "child.insurance",
            "guardian1", "guardian1.name", "guardian1.relationship", "guardian1.phone",
            // Only of a second guardian the parent adds: the guardian himself is optional.
            "guardian2.phone", "guardian2.email",
        }));
        Assert.That(modes.ToDictionary().Values, Has.None.EqualTo(Hidden));
    }

    [TestCaseSource(nameof(FreeKeys))]
    public void EveryFreeField_TakesEveryMode(string key)
    {
        foreach (var mode in Enum.GetValues<ApplicationFieldMode>())
        {
            var (stored, requireBirthNumber, error) = ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { [key] = mode }, true);

            Assert.That(error, Is.Null);
            Assert.That(ApplicationFieldModes.Resolve(stored, requireBirthNumber)[key], Is.EqualTo(mode), $"{key} {mode}");
        }
    }

    [TestCaseSource(nameof(LockedKeys))]
    public void ALockedField_TakesRequiredOnly(string key)
    {
        foreach (var mode in new[] { Hidden, Optional })
        {
            var refused = ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { [key] = mode }, true);
            Assert.That(refused.Error, Does.Contain("vždy povinné"), $"{key} {mode}");
        }

        var taken = ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { [key] = Required }, true);
        Assert.That((taken.Error, taken.Stored), Is.EqualTo(((string?)null, (Dictionary<string, string>?)null)), "the answer of the API may be sent back as it is");
        Assert.That(ApplicationFieldModes.Resolve(new Dictionary<string, string> { [key] = "Hidden" }, true)[key], Is.EqualTo(Required), "whatever the database says");
    }

    [Test]
    public void AnUnknownField_OrAModeThatDoesNotExist_IsRefused()
    {
        Assert.That(ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { ["child.shoeSize"] = Optional }, true).Error, Does.Contain("neznámé pole"));
        Assert.That(ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { ["child.gender"] = (ApplicationFieldMode)9 }, true).Error, Does.Contain("Pohlaví"));
    }

    // A database a newer version wrote to: the keys and modes this one does not know count as not set.
    [Test]
    public void StoredKeysAndModesThisVersionDoesNotKnow_CountAsNotSet()
    {
        var modes = ApplicationFieldModes.Resolve(new Dictionary<string, string> { ["parentNote"] = "Sometimes", ["child.shoeSize"] = "Required", ["child.insurance"] = "7" }, true);

        Assert.That((modes["parentNote"], modes["child.insurance"]), Is.EqualTo((Optional, Required)));
    }

    [TestCase("guardian1")]
    [TestCase("guardian2")]
    public void AHiddenSection_HidesItsFields_AndForgetsTheirSettings(string section)
    {
        var fields = ApplicationFieldCatalog.All.Where(f => f.Section == section).Select(f => f.Key).ToList();
        var before = fields.ToDictionary(f => f, _ => Required.ToString());

        var (stored, _, _) = ApplicationFieldModes.Apply(before, true, new Dictionary<string, ApplicationFieldMode> { [section] = Hidden }, true);

        Assert.That(stored, Is.EqualTo(new Dictionary<string, string> { [section] = "Hidden" }));
        Assert.That(fields.Select(f => ApplicationFieldModes.Resolve(stored, true)[f]), Is.All.EqualTo(Hidden));
        Assert.That(fields.Select(f => ApplicationFieldModes.Resolve(new Dictionary<string, string>(before) { [section] = "Hidden" }, true)[f]), Is.All.EqualTo(Hidden),
            "also when the database still holds them");

        var (shown, _, _) = ApplicationFieldModes.Apply(stored, true, new Dictionary<string, ApplicationFieldMode> { [section] = Optional }, true);
        Assert.That(fields.Select(f => ApplicationFieldModes.Resolve(shown, true)[f]), Is.EqualTo(fields.Select(f => ApplicationFieldCatalog.Find(f)!.DefaultMode)));
    }

    [Test]
    public void ARequestChangesOnlyTheKeysItCarries()
    {
        var before = new Dictionary<string, string> { ["child.gender"] = "Required", ["parentNote"] = "Hidden" };

        var (kept, _, _) = ApplicationFieldModes.Apply(before, true, null, true);
        var (changed, _, _) = ApplicationFieldModes.Apply(before, true, new Dictionary<string, ApplicationFieldMode> { ["child.gender"] = Hidden }, true);

        Assert.That(kept, Is.EqualTo(before), "null keeps the settings");
        Assert.That(changed, Is.EqualTo(new Dictionary<string, string> { ["child.gender"] = "Hidden", ["parentNote"] = "Hidden" }));
        Assert.That(ApplicationFieldModes.Apply(null, true, null, true).Stored, Is.Null, "an event without settings stays without them");
    }

    // Both directions between the old switch and the settings: the switch is true exactly when the mode is Required.
    [TestCase(Hidden, false)]
    [TestCase(Optional, false)]
    [TestCase(Required, true)]
    public void TheModeOfTheBirthNumber_SetsTheOldSwitch_WhateverTheRequestSaysInIt(ApplicationFieldMode mode, bool expected)
    {
        foreach (var requested in new[] { true, false })
        {
            foreach (var current in new[] { true, false })
            {
                var (stored, requireBirthNumber, _) = ApplicationFieldModes.Apply(null, current, new Dictionary<string, ApplicationFieldMode> { ["child.birthNumber"] = mode }, requested);

                Assert.That(requireBirthNumber, Is.EqualTo(expected), $"the settings win over the switch {requested}");
                Assert.That(ApplicationFieldModes.Resolve(stored, requireBirthNumber)["child.birthNumber"], Is.EqualTo(mode));
            }
        }
    }

    [TestCase(Required, true, Required)]
    [TestCase(Required, false, Hidden)]
    [TestCase(Hidden, true, Required)]
    [TestCase(Hidden, false, Hidden)]
    [TestCase(Optional, true, Required)]
    [TestCase(Optional, false, Optional, Description = "a client that only knows the switch repeats the false it read; an optional birth number stays optional")]
    public void TheOldSwitchAlone_ChangesTheMode_OnlyWhenItDiffers(ApplicationFieldMode current, bool requested, ApplicationFieldMode expected)
    {
        var (stored, requireBirthNumber, _) = ApplicationFieldModes.Apply(null, true, new Dictionary<string, ApplicationFieldMode> { ["child.birthNumber"] = current }, true);

        var (after, afterSwitch, _) = ApplicationFieldModes.Apply(stored, requireBirthNumber, null, requested);

        Assert.That(ApplicationFieldModes.Resolve(after, afterSwitch)["child.birthNumber"], Is.EqualTo(expected));
        Assert.That(afterSwitch, Is.EqualTo(expected == Required));
    }

    [Test]
    public void TheAnswerOfTheApi_ResolvesToTheSameModes()
    {
        var modes = Resolve(false, ("child.gender", Required), ("guardian1", Hidden), ("child.birthNumber", Optional));

        Assert.That(ApplicationFieldModes.FromResponse(modes.ToDictionary()).ToDictionary(), Is.EqualTo(modes.ToDictionary()));
        Assert.That(ApplicationFieldModes.FromResponse(null)["child.insurance"], Is.EqualTo(Required), "an answer without the settings has the defaults");
    }

    [TestCase(Hidden, false, false)]
    [TestCase(Hidden, true, true, Description = "a value from the time the field was asked for stays visible")]
    [TestCase(Optional, false, true)]
    [TestCase(Required, false, true)]
    public void AField_IsShown_WhenAskedForOrFilled(ApplicationFieldMode mode, bool hasValue, bool expected) =>
        Assert.That(Resolve(true, ("child.gender", mode)).IsShown("child.gender", hasValue), Is.EqualTo(expected));
}
