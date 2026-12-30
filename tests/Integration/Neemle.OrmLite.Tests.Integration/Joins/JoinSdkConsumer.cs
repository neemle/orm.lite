namespace Neemle.OrmLite.Tests.Integration.Joins;

internal static class JoinSdkConsumer
{
    internal const string Source = JoinConsumerFixture.Source + """


        [Table("join_external")]
        public sealed class ExternalSchema
        {
            [Key] public Guid Id { get; set; }
            public string? Label { get; set; }
        }

        public static class Read
        {
            private static readonly Guid Full = Guid.Parse("00000001-0000-0000-0000-000000000000");
            private static readonly Guid Empty = Guid.Parse("00000002-0000-0000-0000-000000000000");

            public static async System.Threading.Tasks.Task<object?[][]> Run(OrmContext database)
            {
                var schema = OrmSchema.Of("join_consumer", ProbeOrm.Descriptor, ExternalSchemaOrm.Descriptor);
                await database.MigrateAsync(schema.Contributions());
                await ProbeOrm.InsertAsync(database, new Probe
                {
                    Id = Full, Name = "Row Alpha", Note = "row note", Enabled = true, Rank = 42, Count = 9000000000L,
                    Edited = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
                });
                await ProbeOrm.InsertAsync(database, new Probe { Id = Empty, Name = "Row Beta", Rank = 43 });
                await ExternalOrm.InsertAsync(database, new External { Id = Full, Label = "row label" });
                await ExternalOrm.InsertAsync(database, new External { Id = Empty });

                var left = ProbeOrm.Query(database).AsJoinSource("left");
                var right = ExternalOrm.Query(database).AsJoinSource("right");
                var select = new JoinSelection();
                var id = select.AddRequired(left.Column(x => x.Id), "id");
                var name = select.AddRequired(left.Column(x => x.Name), "name");
                var note = select.Add(left.Column(x => x.Note), "note");
                var enabled = select.AddRequired(left.Column(x => x.Enabled), "enabled");
                var rank = select.AddRequired(left.Column(x => x.Rank), "rank");
                var count = select.AddRequired(left.Column(x => x.Count), "count");
                var edited = select.Add(left.Column(x => x.Edited), "edited");
                var lower = select.AddRequired(left.Column(x => x.Lower), "lowerName");
                var externalId = select.AddRequired(right.Column(x => x.Id), "externalId");
                var label = select.Add(right.Column(x => x.Label), "label");

                var rows = await Joined.From(left, new JoinLimits(2, 16, 16, 16, 8))
                    .InnerJoin(right, left.Column(x => x.Id).Equal(right.Column(x => x.Id)))
                    .OrderBy(left.Column(x => x.Rank))
                    .ToListAsync(select);

                var read = new object?[rows.Count][];
                for (var index = 0; index < rows.Count; index++)
                {
                    var row = rows[index];
                    read[index] = new object?[]
                    {
                        row.Get(id).Value,
                        row.Get(name).Value,
                        row.Get(note).IsNull ? null : (object?)row.Get(note).Value,
                        row.Get(enabled).Value,
                        row.Get(rank).Value,
                        row.Get(count).Value,
                        row.Get(edited).IsNull ? null : (object?)row.Get(edited).Value,
                        row.Get(lower).Value,
                        row.Get(externalId).Value,
                        row.Get(label).IsNull ? null : (object?)row.Get(label).Value,
                    };
                }

                return read;
            }
        }
        """;
}
