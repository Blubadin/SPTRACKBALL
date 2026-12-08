using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Built-in templates and editing a template (T08a; tagging spec section 2). No schema change.</summary>
public sealed partial class ProjectStore
{
    /// <summary>
    /// Puts the built-in templates (Basic, Standard, Research) into the project the first time. Idempotent: a built-in that is already there (by its
    /// fixed id) is left exactly as it is, so calling again, or opening an old project, adds nothing and replaces nothing. One transaction.
    /// </summary>
    /// <returns>The three built-in templates as they are stored.</returns>
    public IReadOnlyList<CodeTemplate> EnsureBuiltInTemplates(string actor)
    {
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var result = new List<CodeTemplate>();
            foreach (var definition in BuiltInTemplates.Definitions)
            {
                var existing = ReadTemplates(c, t, definition.Template.Id).SingleOrDefault();
                if (existing is null)
                {
                    SaveTemplateCore(c, t, definition.Template, definition.Buttons, actor, "EnsureBuiltInTemplate");
                    existing = definition.Template;
                }

                result.Add(existing);
            }

            return (IReadOnlyList<CodeTemplate>)result;
        });
    }

    /// <summary>All templates, built-in first (Basic, Standard, Research) and then Custom ones by name.</summary>
    public IReadOnlyList<CodeTemplate> ListTemplates() => _db.Read((c, t) => ReadTemplates(c, t, null)
        .OrderBy(x => x.Level == TemplateLevel.Custom ? 1 : 0).ThenBy(x => (int)x.Level).ThenBy(x => x.Name, StringComparer.Ordinal).ToList());

    /// <summary>
    /// Saves an edited button list (F-13: every button can be changed). A built-in template (level other than Custom) is never changed: the edit is saved as
    /// a NEW Custom template (new id, version 1) so the original stays for comparing research results. A Custom template is updated in place and its version
    /// goes up by one (an event stores the version it was tagged with). One transaction.
    /// </summary>
    /// <param name="templateId">The template that was edited.</param>
    /// <param name="buttons">The new button list in panel order. <see cref="CodeButton.TemplateId"/> is ignored; it is set to the saved template.</param>
    /// <param name="actor">Who.</param>
    /// <param name="customName">Name for a new Custom copy (default: the original name plus " (custom)"). Ignored when a Custom template is updated.</param>
    /// <returns>The template that now holds the edit.</returns>
    public CodeTemplate SaveTemplateEdit(Guid templateId, IReadOnlyList<CodeButton> buttons, string actor, string? customName = null)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        RequireActor(actor);
        if (buttons.Count == 0) throw new StorageException(StorageErrorCodes.InvalidValue, "A template needs at least one button.");
        if (buttons.Select(b => b.Code).Distinct(StringComparer.Ordinal).Count() != buttons.Count)
            throw new StorageException(StorageErrorCodes.InvalidValue, "Two buttons of a template cannot have the same code.");

        return _db.Write((c, t) =>
        {
            var original = ReadTemplates(c, t, templateId).SingleOrDefault()
                           ?? throw new StorageException(StorageErrorCodes.NotFound, "No such template.");
            CodeTemplate target;
            if (original.Level == TemplateLevel.Custom)
            {
                target = original with { Version = original.Version + 1 };
            }
            else
            {
                var name = string.IsNullOrWhiteSpace(customName) ? original.Name + " (custom)" : customName.Trim();
                target = new CodeTemplate { Id = Guid.NewGuid(), Name = name, Level = TemplateLevel.Custom, Version = 1 };
            }

            var rebased = buttons.Select(b => b with { TemplateId = target.Id }).ToArray();
            SaveTemplateCore(c, t, target, rebased, actor, original.Level == TemplateLevel.Custom ? "EditTemplate" : "CopyTemplateAsCustom");
            return target;
        });
    }

    /// <summary>Gets a specific historical or current version of a template, or null when not found (F-14).</summary>
    public CodeTemplate? GetTemplate(Guid id, int version) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from code_template_versions where template_id = $p0 and version = $p1", Sql.Id(id), version)
            .Select(r => new CodeTemplate
            {
                Id = r.Guid("template_id"),
                Name = r.Str("name"),
                Level = r.Enum<TemplateLevel>("level"),
                Version = (int)r.Long("version"),
            }).SingleOrDefault());

    /// <summary>Buttons of a specific template version in panel order (F-14).</summary>
    public IReadOnlyList<CodeButton> ListButtons(Guid templateId, int version) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from code_button_versions where template_id = $p0 and template_version = $p1 order by position", Sql.Id(templateId), version)
            .Select(ToButton).ToList());

    /// <summary>Resolves one button definition at the exact <paramref name="version"/> an event was tagged with, or null when missing.</summary>
    public CodeButton? GetButton(Guid templateId, int version, string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return _db.Read((c, t) =>
            Sql.Query(c, t, "select * from code_button_versions where template_id = $p0 and template_version = $p1 and code = $p2", Sql.Id(templateId), version, code)
                .Select(ToButton).SingleOrDefault());
    }

    private static List<CodeTemplate> ReadTemplates(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t, Guid? id) =>
        (id is { } one
            ? Sql.Query(c, t, "select * from code_templates where id = $p0", Sql.Id(one))
            : Sql.Query(c, t, "select * from code_templates")).Select(r => new CodeTemplate
        {
            Id = r.Guid("id"),
            Name = r.Str("name"),
            Level = r.Enum<TemplateLevel>("level"),
            Version = (int)r.Long("version"),
        }).ToList();
}
