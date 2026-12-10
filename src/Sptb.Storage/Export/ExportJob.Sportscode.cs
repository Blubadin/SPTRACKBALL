using System.Globalization;
using System.Text;
using System.Xml;
using Sptb.Domain;
using Sptb.Storage.Export;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    private sealed partial class ExportJob
    {
        /// <summary>
        /// Hudl Sportscode XML (<c>&lt;file&gt;&lt;ALL_INSTANCES&gt;&lt;instance&gt;</c> with ID, start, end (seconds), code and labels). One file when one video has instances (<c>sportscode.xml</c>), else one per video
        /// (<c>sportscode_&lt;first 12 hex of the video id&gt;.xml</c>). An event of a video that is not constant frame rate, or that starts after the last frame, has no exact time and is left out (counted in the manifest).
        /// </summary>
        private void WriteSportscode()
        {
            var perVideo = new List<(Video Video, List<Event> Events)>();
            foreach (var video in _videos)
            {
                var list = _events.Where(e => e.VideoId == video.Id).ToList();
                if (list.Count > 0) perVideo.Add((video, list));
            }

            var staged = new List<(Video Video, List<Event> Instances)>();
            foreach (var (video, events) in perVideo)
            {
                var instances = new List<Event>();
                foreach (var e in events)
                {
                    if (!video.IsConstantFrameRate || video.FrameRateNum <= 0 || video.FrameRateDen <= 0)
                    {
                        _sportscodeSkipped++;
                        continue;
                    }

                    var button = ButtonOf(e);
                    var lead = button?.LeadMs ?? BuiltInTemplates.DefaultLeadMs;
                    var lag = button?.LagMs ?? BuiltInTemplates.DefaultLagMs;
                    if (!ClipPlanner.TryPlan(e.Span, lead, lag, ClipVideoTiming.From(video), out var range) || range is null)
                    {
                        _sportscodeSkipped++;
                        continue;
                    }

                    instances.Add(e);
                }

                if (instances.Count > 0) staged.Add((video, instances));
            }

            for (var i = 0; i < staged.Count; i++)
            {
                var name = staged.Count == 1 ? ExportConstants.SportscodeFileName : "sportscode_" + staged[i].Video.Id.Hex[..12] + ".xml";
                WriteSportscodeFile(name, staged[i].Instances);
                AddFile(name, "sportscode", "xml", null, staged[i].Instances.Count, staged[i].Video.Id.Hex);
            }
        }

        private void WriteSportscodeFile(string name, List<Event> instances)
        {
            var video = _videoById[instances[0].VideoId];
            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                Indent = true,
                IndentChars = "  ",
                NewLineChars = "\n",
                NewLineHandling = NewLineHandling.Entitize,
                CheckCharacters = true,
            };
            using var stream = new FileStream(Path.Combine(_temp, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var xml = XmlWriter.Create(stream, settings);
            xml.WriteStartDocument();
            xml.WriteStartElement("file");
            xml.WriteStartElement("ALL_INSTANCES");
            var id = 0;
            foreach (var e in instances)
            {
                id++;
                var button = ButtonOf(e);
                var lead = button?.LeadMs ?? BuiltInTemplates.DefaultLeadMs;
                var lag = button?.LagMs ?? BuiltInTemplates.DefaultLagMs;
                var range = ClipPlanner.Plan(e.Span, lead, lag, ClipVideoTiming.From(video));
                xml.WriteStartElement("instance");
                xml.WriteElementString("ID", id.ToString(CultureInfo.InvariantCulture));
                xml.WriteElementString("start", SportscodeTime.SecondsText(range.Span.Start, video.FrameRateNum, video.FrameRateDen));
                // The clip ends AT THE END of its last frame, so the end time is that of frame End + 1.
                xml.WriteElementString("end", SportscodeTime.SecondsText(range.Span.End + 1, video.FrameRateNum, video.FrameRateDen));
                xml.WriteElementString("code", Clean(e.Code));

                if (e.TeamId.TryGetValue(out var team) && _teamById.TryGetValue(team, out var teamRow)) Label(xml, "Team", teamRow.Name);
                if (e.PlayerId.TryGetValue(out var player) && _playerById.TryGetValue(player, out var playerRow)) Label(xml, "Player", playerRow.DisplayName);
                if (e.Outcome.TryGetValue(out var outcome)) Label(xml, "Outcome", outcome);
                var (half, _) = ResolveHalf(e);
                if (half.TryGetValue(out var halfIndex)) Label(xml, "Half", halfIndex.ToString(CultureInfo.InvariantCulture));
                if (button is not null && button.SpadlType.TryGetValue(out var spadl)) Label(xml, "SPADL", spadl);
                if (_playlistsOfEvent.TryGetValue(e.Id, out var playlists))
                {
                    foreach (var playlist in playlists) Label(xml, "Playlist", playlist);
                }

                foreach (var (key, value) in e.Descriptors.OrderBy(kv => kv.Key, StringComparer.Ordinal)) Label(xml, key, value);
                xml.WriteEndElement(); // instance
            }

            xml.WriteEndElement(); // ALL_INSTANCES
            xml.WriteEndElement(); // file
            xml.WriteEndDocument();
        }

        private static void Label(XmlWriter xml, string group, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return; // a label with no text says nothing
            xml.WriteStartElement("label");
            xml.WriteElementString("group", Clean(group));
            xml.WriteElementString("text", Clean(text));
            xml.WriteEndElement();
        }

        /// <summary>Removes the characters XML 1.0 cannot hold (control characters, unpaired surrogates). Nothing else is changed.</summary>
        internal static string Clean(string text)
        {
            var sb = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    sb.Append(ch).Append(text[i + 1]);
                    i++;
                }
                else if (XmlConvert.IsXmlChar(ch))
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }
    }
}
