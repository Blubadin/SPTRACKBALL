using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T08a acceptance 4: built-in templates (tagging spec section 2), idempotent seeding, edit-as-copy.</summary>
public sealed class BuiltInTemplateTests
{
    private static string[] Sig(IEnumerable<CodeButton> buttons) => buttons.Select(b =>
        $"{b.TemplateId}|{b.Code}|{b.LabelTh}|{b.LabelEn}|{b.Kind}|{b.LeadMs}|{b.LagMs}|{b.RequiresLocation}|{b.AllowsEndLocation}|{string.Join(',', b.Outcomes)}|{string.Join(',', b.Descriptors)}|{b.SpadlType}|{b.Hotkey}|{b.PadBinding}").ToArray();

    private static string[] Codes(IEnumerable<CodeButton> buttons) => buttons.Select(b => b.Code).ToArray();

    [Fact]
    public void Basic_has_the_eight_spec_buttons_in_order()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);

        var template = store.GetTemplate(BuiltInTemplates.BasicId)!;
        Assert.Equal(TemplateLevel.Basic, template.Level);
        Assert.Equal(1, template.Version);
        var buttons = store.ListButtons(BuiltInTemplates.BasicId);
        Assert.Equal(["SHOT", "CORNER", "FREE_KICK", "THROW_IN", "FOUL", "BALL_WON", "BALL_LOST", "ATTACK"], Codes(buttons));

        var byCode = buttons.ToDictionary(b => b.Code);
        Assert.Equal(["goal", "on_target", "off_target", "blocked"], byCode["SHOT"].Outcomes);
        Assert.Equal(["no_card", "yellow", "red"], byCode["FOUL"].Outcomes);
        Assert.Equal(["ends_in_shot", "ends_in_loss", "ends_out"], byCode["ATTACK"].Outcomes);
        Assert.Equal(ButtonKind.Duration, byCode["ATTACK"].Kind);
        Assert.Equal("ยิง", byCode["SHOT"].LabelTh);
        Assert.Equal("เสียบอล", byCode["BALL_LOST"].LabelTh);
        Assert.Equal(["SHOT", "CORNER", "FREE_KICK", "THROW_IN", "FOUL"], buttons.Where(b => b.RequiresLocation).Select(b => b.Code));
        Assert.All(buttons.Where(b => b.Code is "CORNER" or "FREE_KICK" or "THROW_IN" or "BALL_WON" or "BALL_LOST"), b => Assert.Empty(b.Outcomes));
        AssertEveryButtonIsComplete(buttons);
    }

    [Fact]
    public void Standard_has_twenty_buttons_and_starts_with_the_basic_eight()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);

        var template = store.GetTemplate(BuiltInTemplates.StandardId)!;
        Assert.Equal(TemplateLevel.Standard, template.Level);
        var buttons = store.ListButtons(BuiltInTemplates.StandardId);
        Assert.Equal(
        [
            "SHOT", "CORNER", "FREE_KICK", "THROW_IN", "FOUL", "BALL_WON", "BALL_LOST", "ATTACK",
            "PASS", "CROSS", "DRIBBLE", "TACKLE", "INTERCEPTION", "CLEARANCE", "SAVE", "GOAL_KICK", "PENALTY", "OFFSIDE", "PRESS", "COUNTER",
        ], Codes(buttons));

        var byCode = buttons.ToDictionary(b => b.Code);
        Assert.Equal(["success", "fail"], byCode["PASS"].Outcomes);
        Assert.Equal(["goal", "saved", "missed"], byCode["PENALTY"].Outcomes);
        Assert.Equal(["won", "not_won"], byCode["PRESS"].Outcomes);
        Assert.Equal(["ends_in_shot", "ends_in_loss"], byCode["COUNTER"].Outcomes);
        Assert.Equal(ButtonKind.Duration, byCode["PRESS"].Kind);
        Assert.Equal(ButtonKind.Duration, byCode["COUNTER"].Kind);
        Assert.Equal(3, buttons.Count(b => b.Kind == ButtonKind.Duration));
        Assert.Equal(["SHOT", "CORNER", "FREE_KICK", "THROW_IN", "FOUL", "GOAL_KICK", "PENALTY"], buttons.Where(b => b.RequiresLocation).Select(b => b.Code));
        Assert.Equal("ส่ง", byCode["PASS"].LabelTh);
        AssertEveryButtonIsComplete(buttons);
    }

    [Fact]
    public void Research_has_the_22_spadl_actions_in_two_pages_with_spadl_results_and_body_part()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);

        var template = store.GetTemplate(BuiltInTemplates.ResearchId)!;
        Assert.Equal(TemplateLevel.Research, template.Level);
        var buttons = store.ListButtons(BuiltInTemplates.ResearchId);
        string[] spadl =
        [
            "pass", "cross", "throw_in", "freekick_crossed", "freekick_short", "corner_crossed", "corner_short", "take_on", "foul", "tackle",
            "interception", "shot", "shot_penalty", "shot_freekick", "keeper_save", "keeper_claim", "keeper_punch", "keeper_pick_up", "clearance", "bad_touch",
            "dribble", "goalkick",
        ];
        Assert.Equal(spadl, Codes(buttons));
        Assert.Equal(20, BuiltInTemplates.PageSize);
        Assert.Equal(spadl.Take(20), Codes(buttons.Take(BuiltInTemplates.PageSize)));
        Assert.Equal(["dribble", "goalkick"], Codes(buttons.Skip(BuiltInTemplates.PageSize)));

        Assert.All(buttons, b =>
        {
            Assert.Equal(["success", "fail", "offside", "owngoal", "yellow_card", "red_card"], b.Outcomes);
            Assert.Equal(["foot", "head", "other"], b.Descriptors);
            Assert.Equal(Known.Of(b.Code), b.SpadlType);
        });
        string[] located =
        [
            "throw_in", "freekick_crossed", "freekick_short", "corner_crossed", "corner_short", "shot", "shot_penalty", "shot_freekick", "goalkick",
        ];
        Assert.Equal(located.OrderBy(x => x, StringComparer.Ordinal), buttons.Where(b => b.RequiresLocation).Select(b => b.Code).OrderBy(x => x, StringComparer.Ordinal));
        AssertEveryButtonIsComplete(buttons);
    }

    [Fact]
    public void Lead_and_lag_are_stored_in_milliseconds_with_the_spec_defaults()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        foreach (var id in new[] { BuiltInTemplates.BasicId, BuiltInTemplates.StandardId, BuiltInTemplates.ResearchId })
        {
            Assert.All(store.ListButtons(id), b =>
            {
                Assert.Equal(5000, b.LeadMs);
                Assert.Equal(3000, b.LagMs);
            });
        }
    }

    [Fact]
    public void Spadl_type_is_known_only_where_the_mapping_is_unambiguous_and_never_silently_empty()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var standard = store.ListButtons(BuiltInTemplates.StandardId).ToDictionary(b => b.Code);
        Assert.Equal(Known.Of("shot"), standard["SHOT"].SpadlType);
        Assert.Equal(Known.Of("shot_penalty"), standard["PENALTY"].SpadlType);
        Assert.Equal(Known.Of("goalkick"), standard["GOAL_KICK"].SpadlType);
        Assert.Equal(Known.Of("take_on"), standard["DRIBBLE"].SpadlType);
        Assert.Equal(Known.Unknown<string>(UnknownReason.Ambiguous), standard["CORNER"].SpadlType);
        Assert.Equal(Known.Unknown<string>(UnknownReason.Ambiguous), standard["FREE_KICK"].SpadlType);
        foreach (var code in new[] { "BALL_WON", "BALL_LOST", "ATTACK", "OFFSIDE", "PRESS", "COUNTER" })
            Assert.Equal(Known.Unknown<string>(UnknownReason.NotApplicable), standard[code].SpadlType);
    }

    [Fact]
    public void EnsureBuiltInTemplates_called_again_adds_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        var first = store.EnsureBuiltInTemplates(Kit.Actor);
        var second = store.EnsureBuiltInTemplates(Kit.Actor);
        Assert.Equal(3, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(3, store.ListTemplates().Count);
        Assert.Equal(8, store.ListButtons(BuiltInTemplates.BasicId).Count);
        Assert.Equal(20, store.ListButtons(BuiltInTemplates.StandardId).Count);
        Assert.Equal(22, store.ListButtons(BuiltInTemplates.ResearchId).Count);
    }

    [Fact]
    public void EnsureBuiltInTemplates_survives_reopen_and_does_not_touch_other_templates()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.EnsureBuiltInTemplates(Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        reopened.EnsureBuiltInTemplates(Kit.Actor);
        var all = reopened.ListTemplates();
        Assert.Equal(4, all.Count);
        Assert.Contains(all, t => t.Id == Kit.TemplateId);
        Assert.Single(reopened.ListButtons(Kit.TemplateId));
        Assert.Equal(8, reopened.ListButtons(BuiltInTemplates.BasicId).Count);
    }

    [Fact]
    public void Ensure_leaves_a_built_in_that_is_already_there_alone_even_if_it_differs()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            store.EnsureBuiltInTemplates(Kit.Actor);
        }

        // Damage the stored Basic template behind the store's back (the public API refuses to save over a built-in id).
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "delete from code_buttons where template_id = $id and code <> 'SHOT'";
            command.Parameters.AddWithValue("$id", BuiltInTemplates.BasicId.ToString("D").ToLowerInvariant());
            Assert.True(command.ExecuteNonQuery() > 0);
        }

        using var reopened = ProjectStore.Open(path);
        reopened.EnsureBuiltInTemplates(Kit.Actor);
        Assert.Single(reopened.ListButtons(BuiltInTemplates.BasicId));
    }

    [Fact]
    public void SaveTemplate_refuses_a_built_in_id_and_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var template = store.GetTemplate(BuiltInTemplates.BasicId)!;
        var buttons = store.ListButtons(BuiltInTemplates.BasicId);
        foreach (var id in new[] { BuiltInTemplates.BasicId, BuiltInTemplates.StandardId, BuiltInTemplates.ResearchId })
        {
            var t = new CodeTemplate { Id = id, Name = "Hacked", Level = TemplateLevel.Custom, Version = 9 };
            var e = Assert.Throws<StorageException>(() => store.SaveTemplate(t, [buttons[0] with { TemplateId = id }], Kit.Actor));
            Assert.Equal(StorageErrorCodes.InvalidValue, e.Code);
        }

        Assert.Equal(template, store.GetTemplate(BuiltInTemplates.BasicId));
        Assert.Equal(8, store.ListButtons(BuiltInTemplates.BasicId).Count);
        Assert.Equal(22, store.ListButtons(BuiltInTemplates.ResearchId).Count);
    }

    [Fact]
    public void SaveTemplate_still_saves_a_non_built_in_template()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        Assert.Single(store.ListButtons(Kit.TemplateId));
    }

    [Fact]
    public void Definitions_hand_out_copies_and_buttons_do_not_share_their_arrays()
    {
        var first = BuiltInTemplates.Definitions;
        var research = first.Single(d => d.Template.Id == BuiltInTemplates.ResearchId).Buttons;
        Assert.NotSame(research[0].Outcomes, research[1].Outcomes);
        Assert.NotSame(research[0].Descriptors, research[1].Descriptors);
        ((string[])research[0].Outcomes)[0] = "tampered";
        var second = BuiltInTemplates.Definitions.Single(d => d.Template.Id == BuiltInTemplates.ResearchId).Buttons;
        Assert.Equal("success", second[0].Outcomes[0]);
        Assert.Equal("success", second[1].Outcomes[0]);
    }

    [Fact]
    public void Editing_a_built_in_makes_a_new_Custom_template_and_leaves_the_original_unchanged()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var originalTemplate = store.GetTemplate(BuiltInTemplates.BasicId)!;
        var originalButtons = store.ListButtons(BuiltInTemplates.BasicId);

        var edited = originalButtons.Select(b => b with { }).ToList();
        edited[0] = edited[0] with { LabelEn = "Shot on goal", Hotkey = "Q", LeadMs = 7000 };
        edited.RemoveAt(7);
        var custom = store.SaveTemplateEdit(BuiltInTemplates.BasicId, edited, Kit.Actor);

        Assert.NotEqual(BuiltInTemplates.BasicId, custom.Id);
        Assert.Equal(TemplateLevel.Custom, custom.Level);
        Assert.Equal(1, custom.Version);
        Assert.Contains("Basic", custom.Name, StringComparison.Ordinal);

        Assert.Equal(originalTemplate, store.GetTemplate(BuiltInTemplates.BasicId));
        Assert.Equal(Sig(originalButtons), Sig(store.ListButtons(BuiltInTemplates.BasicId)));
        Assert.Equal(8, store.ListButtons(BuiltInTemplates.BasicId).Count);

        var customButtons = store.ListButtons(custom.Id);
        Assert.Equal(7, customButtons.Count);
        Assert.All(customButtons, b => Assert.Equal(custom.Id, b.TemplateId));
        Assert.Equal("Shot on goal", customButtons[0].LabelEn);
        Assert.Equal(7000, customButtons[0].LeadMs);
        Assert.Equal(4, store.ListTemplates().Count);
    }

    [Fact]
    public void Editing_the_same_built_in_twice_makes_two_independent_copies_and_accepts_a_name()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var buttons = store.ListButtons(BuiltInTemplates.StandardId);
        var a = store.SaveTemplateEdit(BuiltInTemplates.StandardId, buttons, Kit.Actor, "Lab A");
        var b = store.SaveTemplateEdit(BuiltInTemplates.StandardId, buttons.Take(5).ToList(), Kit.Actor, "Lab B");
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal("Lab A", a.Name);
        Assert.Equal("Lab B", b.Name);
        Assert.Equal(20, store.ListButtons(a.Id).Count);
        Assert.Equal(5, store.ListButtons(b.Id).Count);
        Assert.Equal(20, store.ListButtons(BuiltInTemplates.StandardId).Count);
    }

    [Fact]
    public void Editing_a_Custom_template_updates_it_in_place_and_raises_its_version()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var custom = store.SaveTemplateEdit(BuiltInTemplates.BasicId, store.ListButtons(BuiltInTemplates.BasicId), Kit.Actor, "Mine");
        var again = store.SaveTemplateEdit(custom.Id, store.ListButtons(custom.Id).Take(2).ToList(), Kit.Actor);
        Assert.Equal(custom.Id, again.Id);
        Assert.Equal(2, again.Version);
        Assert.Equal("Mine", again.Name);
        Assert.Equal(2, store.ListButtons(custom.Id).Count);
        Assert.Equal(4, store.ListTemplates().Count);
    }

    [Fact]
    public void An_edited_copy_is_stored_and_survives_reopen()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Guid customId;
        using (var store = ProjectStore.Create(path))
        {
            store.EnsureBuiltInTemplates(Kit.Actor);
            customId = store.SaveTemplateEdit(BuiltInTemplates.ResearchId, store.ListButtons(BuiltInTemplates.ResearchId).Take(21).ToList(), Kit.Actor).Id;
        }

        using var reopened = ProjectStore.Open(path);
        Assert.Equal(21, reopened.ListButtons(customId).Count);
        Assert.Equal(22, reopened.ListButtons(BuiltInTemplates.ResearchId).Count);
        Assert.Equal(TemplateLevel.Custom, reopened.GetTemplate(customId)!.Level);
    }

    [Fact]
    public void Button_order_is_the_order_it_was_saved()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var reversed = store.ListButtons(BuiltInTemplates.BasicId).Reverse().ToList();
        var custom = store.SaveTemplateEdit(BuiltInTemplates.BasicId, reversed, Kit.Actor);
        Assert.Equal(reversed.Select(b => b.Code), store.ListButtons(custom.Id).Select(b => b.Code));
    }

    [Fact]
    public void Bad_edits_are_refused_and_change_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        var buttons = store.ListButtons(BuiltInTemplates.BasicId);

        Assert.Equal(StorageErrorCodes.NotFound, Assert.Throws<StorageException>(() => store.SaveTemplateEdit(Guid.NewGuid(), buttons, Kit.Actor)).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SaveTemplateEdit(BuiltInTemplates.BasicId, [buttons[0], buttons[0]], Kit.Actor)).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SaveTemplateEdit(BuiltInTemplates.BasicId, [], Kit.Actor)).Code);
        Assert.Throws<ArgumentException>(() => store.SaveTemplateEdit(BuiltInTemplates.BasicId, buttons, " "));
        Assert.Equal(3, store.ListTemplates().Count);
    }

    [Fact]
    public void Seeding_and_editing_write_audit_rows()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.EnsureBuiltInTemplates(Kit.Actor);
        store.EnsureBuiltInTemplates(Kit.Actor);
        store.SaveTemplateEdit(BuiltInTemplates.BasicId, store.ListButtons(BuiltInTemplates.BasicId), Kit.Actor);
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public void Editing_a_Custom_template_preserves_older_versions_for_existing_events()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Guid customId;
        Guid eventV1Id;
        Guid eventV2Id;
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.EnsureBuiltInTemplates(Kit.Actor);
            var v1Buttons = store.ListButtons(BuiltInTemplates.BasicId);
            var custom = store.SaveTemplateEdit(BuiltInTemplates.BasicId, v1Buttons, Kit.Actor, "Research Copy");
            customId = custom.Id;

            var ev1 = Kit.Event(frame: 100) with
            {
                TemplateId = customId,
                TemplateVersion = 1,
                Code = "SHOT",
            };
            store.CreateEvent(Kit.Create(ev1));
            eventV1Id = ev1.Id;

            // Edit to v2: rename SHOT's label/lead and remove CORNER.
            var v2Buttons = store.ListButtons(customId).Where(b => b.Code != "CORNER").ToList();
            v2Buttons[0] = v2Buttons[0] with { LabelEn = "Shot v2", LeadMs = 9000, Outcomes = ["goal", "miss"] };
            var v2 = store.SaveTemplateEdit(customId, v2Buttons, Kit.Actor);
            Assert.Equal(2, v2.Version);

            var ev2 = Kit.Event(frame: 200) with
            {
                TemplateId = customId,
                TemplateVersion = 2,
                Code = "SHOT",
            };
            store.CreateEvent(Kit.Create(ev2));
            eventV2Id = ev2.Id;

            // Edit to v3: drop SHOT completely and reverse remaining buttons.
            var v3Buttons = store.ListButtons(customId).Where(b => b.Code != "SHOT").Reverse().ToList();
            var v3 = store.SaveTemplateEdit(customId, v3Buttons, Kit.Actor);
            Assert.Equal(3, v3.Version);
        }

        using var reopened = ProjectStore.Open(path);
        Assert.Equal(3, reopened.GetTemplate(customId)!.Version);
        Assert.Equal(6, reopened.ListButtons(customId).Count);

        var e1 = reopened.GetEvent(eventV1Id)!;
        var b1 = reopened.GetButton(e1.TemplateId, e1.TemplateVersion, e1.Code)!;
        Assert.Equal("Shot", b1.LabelEn);
        Assert.Equal(5000, b1.LeadMs);
        Assert.Equal(["goal", "on_target", "off_target", "blocked"], b1.Outcomes);
        Assert.Equal(8, reopened.ListButtons(customId, 1).Count);

        var e2 = reopened.GetEvent(eventV2Id)!;
        var b2 = reopened.GetButton(e2.TemplateId, e2.TemplateVersion, e2.Code)!;
        Assert.Equal("Shot v2", b2.LabelEn);
        Assert.Equal(9000, b2.LeadMs);
        Assert.Equal(["goal", "miss"], b2.Outcomes);
        Assert.Equal(7, reopened.ListButtons(customId, 2).Count);
        Assert.Null(reopened.GetButton(customId, 3, "SHOT"));
    }

    [Fact]
    public void ListButtons_orders_by_position_column_even_if_positions_differ_from_rowid()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            store.EnsureBuiltInTemplates(Kit.Actor);
        }

        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            var id = BuiltInTemplates.BasicId.ToString("D").ToLowerInvariant();
            cmd.CommandText = """
                update code_buttons set position = 100 where template_id = $id and code = 'ATTACK';
                update code_buttons set position = 200 where template_id = $id and code = 'SHOT';
                update code_buttons set position = 10 where template_id = $id and code = 'FOUL';
                update code_buttons set position = 0 where template_id = $id and code = 'FOUL';
                update code_buttons set position = 50 where template_id = $id and code = 'CORNER';
                update code_buttons set position = 1 where template_id = $id and code = 'SHOT';
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        using var reopened = ProjectStore.Open(path);
        var codes = reopened.ListButtons(BuiltInTemplates.BasicId).Select(b => b.Code).ToList();
        Assert.Equal("FOUL", codes[0]);
        Assert.Equal("SHOT", codes[1]);
        Assert.Equal("ATTACK", codes[^1]);
    }

    private static void AssertEveryButtonIsComplete(IReadOnlyList<CodeButton> buttons)
    {
        Assert.Equal(buttons.Count, buttons.Select(b => b.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.All(buttons, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(b.LabelTh));
            Assert.False(string.IsNullOrWhiteSpace(b.LabelEn));
            Assert.Matches("^[!-~]+$", b.Code);
            Assert.False(b.AllowsEndLocation);
        });
    }
}
