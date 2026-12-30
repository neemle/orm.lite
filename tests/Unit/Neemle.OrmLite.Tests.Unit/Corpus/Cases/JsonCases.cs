namespace Neemle.OrmLite.Tests.Corpus.Cases;

internal static class JsonCases
{
    private const string G = "json";

    public static void Register(CorpusRun run)
    {
        var a = CorpusWorld.RowA;
        var legacy = new MovedFieldKey("legacy_name");
        var other = new MovedFieldKey("other_field");
        var third = new MovedFieldKey("third_field");
        var document = Jsonb.Parse("{\"a\":1}");
        var values = new List<string> { "red", "green", "blue" };
        var single = new List<string> { "only" };

        run.Select<CorpusNote>(G, "where-jsonb-parameter-is-cast", q => q.Where(n => n.Payload == document));
        run.Select<CorpusNote>(G, "where-key-equals-text", q => q.Where(n => Db.JsonKeyEquals(n.Payload, "name", "alpha", JsonValueOrder.Text)));
        run.Select<CorpusNote>(G, "where-key-equals-number", q => q.Where(n => Db.JsonKeyEquals(n.Payload, "count", "10", JsonValueOrder.Number)));
        run.Select<CorpusNote>(G, "where-key-equals-boolean", q => q.Where(n => Db.JsonKeyEquals(n.Payload, "flag", "true", JsonValueOrder.Boolean)));
        run.Select<CorpusNote>(G, "where-has-key", q => q.Where(n => Db.JsonHasKey(n.Payload, "name")));
        run.Select<CorpusNote>(G, "where-array-contains-string", q => q.Where(n => Db.JsonArrayContainsString(n.Payload, "tags", "red")));
        run.Select<CorpusNote>(G, "where-array-contains-any-several", q => q.Where(n => Db.JsonArrayContainsAny(n.Payload, "tags", values)));
        run.Select<CorpusNote>(G, "where-array-contains-any-one", q => q.Where(n => Db.JsonArrayContainsAny(n.Payload, "tags", single)));
        run.Select<CorpusNote>(G, "where-json-terms-parameter-order", q => q.Where(n => n.Rank > 1 && Db.JsonKeyEquals(n.Payload, "k", "v", JsonValueOrder.Text) && Db.JsonHasKey(n.Meta, "m")));
        run.Select<CorpusNote>(G, "where-moved-field-is-null", q => q.Where(n => Db.MovedFieldIsNull(n.Meta, legacy)));
        run.Select<CorpusNote>(G, "where-moved-field-equals-string", q => q.Where(n => Db.MovedFieldEquals(n.Meta, legacy, "x")));
        run.Select<CorpusNote>(G, "where-moved-field-equals-integer", q => q.Where(n => Db.MovedFieldEquals(n.Meta, legacy, 5)));
        run.Select<CorpusNote>(G, "where-moved-field-equals-guid", q => q.Where(n => Db.MovedFieldEquals(n.Meta, legacy, a)));
        run.Select<CorpusNote>(G, "where-moved-field-contains", q => q.Where(n => Db.MovedFieldContains(n.Meta, legacy, "a_b%")));
        run.Select<CorpusNote>(G, "where-moved-field-terms-combined", q => q.Where(n => Db.MovedFieldIsNull(n.Meta, other) || Db.MovedFieldEquals(n.Meta, legacy, "x")));
        run.Select<CorpusTask>(G, "where-json-on-soft-entity", q => q.Where(t => Db.JsonHasKey(t.Doc, "k")));

        run.Select<CorpusNote>(G, "order-json-key-ascending-nulls-last", q => q.OrderByJsonKey(n => n.Payload, new JsonKey("name"), false, false));
        run.Select<CorpusNote>(G, "order-json-key-descending-nulls-first", q => q.OrderByJsonKey(n => n.Payload, new JsonKey("name"), true, true));
        run.Select<CorpusNote>(G, "order-json-key-then-by", q => q.OrderBy(n => n.Title).ThenByJsonKey(n => n.Payload, new JsonKey("name"), true, false));
        run.Select<CorpusNote>(G, "order-json-key-parameter-order", q => q.Where(n => n.Title == "w").OrderByJsonKey(n => n.Payload, new JsonKey("k"), false, true));
        run.Select<CorpusNote>(G, "order-moved-field-number-or-epoch-millis", q => q.OrderByMovedFieldNumberOrEpochMillis(n => n.Meta, legacy, n => n.CreatedAt));

        JsonKeyOrdering Ordering(string key, bool desc, bool nullsFirst, JsonValueOrder order, params string[] arrangement) =>
            new(new JsonKey(key), desc, nullsFirst, order, arrangement);

        run.Select<CorpusNote>(G, "order-json-key-of-text", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("label", false, false, JsonValueOrder.Text)));
        run.Select<CorpusNote>(G, "order-json-key-of-number-descending", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("rank", true, true, JsonValueOrder.Number)));
        run.Select<CorpusNote>(G, "order-json-key-of-boolean", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("flag", false, true, JsonValueOrder.Boolean)));
        run.Select<CorpusNote>(G, "order-json-key-of-arranged", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("state", false, false, JsonValueOrder.Text, "open", "closed", "done")));
        run.Select<CorpusNote>(G, "order-json-key-of-soft-other-adds-live-term", q => q.OrderByJsonKeyOf<CorpusTask>((n, t) => t.ProjectId == n.OwnerId, t => t.Doc, Ordering("k", false, false, JsonValueOrder.Text)));
        run.Select<CorpusNote>(G, "order-json-key-of-then-by", q => q.OrderBy(n => n.Title).ThenByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("rank", true, false, JsonValueOrder.Number)));
        run.Select<CorpusNote>(G, "order-json-key-of-with-correlation-value", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id && t.Position > 1, t => t.Doc, Ordering("rank", false, false, JsonValueOrder.Number)));
        run.Select<CorpusNote>(G, "order-two-json-key-of-aliases", q => q.OrderByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("a", false, false, JsonValueOrder.Text)).ThenByJsonKeyOf<CorpusTag>((n, t) => t.NoteId == n.Id, t => t.Doc, Ordering("b", true, true, JsonValueOrder.Boolean)));

        run.Update<CorpusNote>(G, "set-json-merge", q => q.SetJsonMerge(n => n.Meta, Jsonb.Parse("{\"a\":1,\"b\":[true]}")).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-merge-after-other-sets", q => q.Set(n => n.Title, "t").SetJsonMerge(n => n.Meta, Jsonb.Parse("{\"a\":1}")).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-remove-then-merge", q => q.SetJsonRemoveThenMerge(n => n.Meta, [legacy, other], [third], Jsonb.Parse("{\"third_field\":1}")).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-remove-then-merge-only-clears", q => q.SetJsonRemoveThenMerge(n => n.Meta, [legacy], [], Jsonb.Parse("{}")).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-remove-then-merge-only-sets", q => q.SetJsonRemoveThenMerge(n => n.Meta, [], [third], Jsonb.Parse("{\"third_field\":2}")).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-member-increment", q => q.SetJsonMemberIncrement(n => n.Meta, legacy, 4).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-member-increment-negative", q => q.SetJsonMemberIncrement(n => n.Meta, legacy, -2).Where(n => n.Id == a));
        run.Update<CorpusNote>(G, "set-json-merge-beside-a-set-of-another-column", q => q.Set(n => n.Payload, Jsonb.Parse("{}")).SetJsonMerge(n => n.Meta, Jsonb.Parse("{\"a\":1}")).Where(n => n.Id == a));
        run.Update<CorpusTask>(G, "set-json-merge-soft-entity", q => q.SetJsonMerge(t => t.Doc, Jsonb.Parse("{\"x\":1}")).Where(t => t.Id == a));
        // ORML-310: one custom field set or removed in one UPDATE; the name and the value are bound, a null removes, upper case is kept.
        run.Update<CorpusCustom>(G, "set-custom-field-text", q => q.SetCustomField(n => n.Fields, "Colour", "red").Where(n => n.Id == a));
        run.Update<CorpusCustom>(G, "set-custom-field-number-after-other-sets", q => q.Set(n => n.Title, "t").SetCustomField(n => n.Fields, "seats", 25).Where(n => n.Id == a));
        run.Update<CorpusCustom>(G, "set-custom-field-null-removes", q => q.SetCustomField<string>(n => n.Fields, "Colour", null).Where(n => n.Id == a));
        run.Update<CorpusCustom>(G, "remove-custom-field", q => q.RemoveCustomField(n => n.Fields, "Colour_9").Where(n => n.Id == a));
        // ORML-311: a custom field read by the kind it must be, filtered and ordered; the name a literal, the value bound.
        var moment = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));
        var day = new DateOnly(2026, 1, 31);
        var seats = 25;
        run.Select<CorpusCustom>(G, "where-custom-field-text-equals", q => q.Where(n => Db.CustomField<string>(n.Fields, "Colour") == "red"));
        run.Select<CorpusCustom>(G, "where-custom-field-number-range-marker-right", q => q.Where(n => 5 <= Db.CustomField<int>(n.Fields, "seats") && Db.CustomField<decimal?>(n.Fields, "price") < 9.5m));
        run.Select<CorpusCustom>(G, "where-custom-field-number-captured", q => q.Where(n => Db.CustomField<long>(n.Fields, "seats") != seats));
        run.Select<CorpusCustom>(G, "where-custom-field-boolean", q => q.Where(n => Db.CustomField<bool?>(n.Fields, "vip") == true));
        run.Select<CorpusCustom>(G, "where-custom-field-boolean-alone", q => q.Where(n => Db.CustomField<bool>(n.Fields, "vip")));
        run.Select<CorpusCustom>(G, "where-custom-field-guid", q => q.Where(n => Db.CustomField<Guid?>(n.Fields, "owner") == a));
        run.Select<CorpusCustom>(G, "where-custom-field-date", q => q.Where(n => Db.CustomField<DateOnly>(n.Fields, "day") >= day));
        run.Select<CorpusCustom>(G, "where-custom-field-instant", q => q.Where(n => Db.CustomField<DateTimeOffset>(n.Fields, "at") < moment));
        run.Select<CorpusCustom>(G, "where-custom-field-is-null", q => q.Where(n => Db.CustomField<int?>(n.Fields, "seats") == null));
        run.Select<CorpusCustom>(G, "where-custom-field-is-not-null", q => q.Where(n => Db.CustomField<string>(n.Fields, "Colour") != null));
        run.Select<CorpusCustom>(G, "where-custom-field-text-range-three-way", q => q.Where(n => string.CompareOrdinal(Db.CustomField<string>(n.Fields, "Colour"), "m") < 0));
        run.Select<CorpusCustom>(G, "where-custom-field-guid-range-three-way", q => q.Where(n => 0 >= Db.CustomField<Guid>(n.Fields, "owner").CompareTo(a)));
        run.Select<CorpusCustom>(G, "where-custom-field-has", q => q.Where(n => Db.CustomFieldHas(n.Fields, "seats")));
        run.Select<CorpusCustom>(G, "where-custom-field-not-has", q => q.Where(n => !Db.CustomFieldHas(n.Fields, "seats")));
        run.Select<CorpusCustom>(G, "where-custom-field-contains", q => q.Where(n => Db.CustomFieldContains(n.Fields, "tags", "red")));
        run.Select<CorpusCustom>(G, "where-custom-field-not-contains", q => q.Where(n => !Db.CustomFieldContains(n.Fields, "tags", "red")));
        run.Select<CorpusCustom>(G, "where-custom-field-terms-parameter-order", q => q.Where(n => n.Title == "w" && Db.CustomField<int>(n.Fields, "seats") > 1 && Db.CustomFieldContains(n.Fields, "tags", "x")));
        run.Select<CorpusCustom>(G, "order-custom-field-number", q => q.OrderBy(n => Db.CustomField<int>(n.Fields, "seats")));
        run.Select<CorpusCustom>(G, "order-custom-field-text-descending-then-instant", q => q.OrderByDescending(n => Db.CustomField<string>(n.Fields, "Colour")).ThenBy(n => Db.CustomField<DateTimeOffset>(n.Fields, "at")));
        run.Select<CorpusCustom>(G, "order-custom-field-boolean-then-by-column", q => q.OrderBy(n => Db.CustomField<bool>(n.Fields, "vip")).ThenByDescending(n => n.Title));
        run.Rec.Statement(G, "update-returning-after-json-merge", () =>
        {
            var q = run.Q<CorpusNote>().SetJsonMerge(n => n.Meta, Jsonb.Parse("{\"a\":1}")).Where(n => n.Id == a);
            return CorpusRun.Read(q, q.CompileUpdateReturning([n => n.Meta]), q.RenderUpdateReturning([n => n.Meta]));
        });
    }
}
