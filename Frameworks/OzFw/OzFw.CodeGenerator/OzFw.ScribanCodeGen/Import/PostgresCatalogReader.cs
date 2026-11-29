using Npgsql;

namespace OzFw.ScribanCodeGen.Import
{
    /// <summary>
    /// PostgreSQL kataloğunu (pg_catalog) okur: kullanıcı tabloları (bölüm ve eklenti tabloları hariç), kolonlar, PK,
    /// FK, tekil kısıt ve tekil index'ler, tablo/kolon açıklamaları. Yalnızca okur; hiçbir şey değiştirmez.
    /// </summary>
    public static class PostgresCatalogReader
    {
        private const string TablesSql = """
            select c.oid::bigint, n.nspname::text, c.relname::text, pg_catalog.obj_description(c.oid, 'pg_class')
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p') and not c.relispartition
              and n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg\_%'
              and not exists (select 1 from pg_catalog.pg_depend d where d.classid = 'pg_catalog.pg_class'::regclass
                              and d.objid = c.oid and d.deptype = 'e')
            order by n.nspname, c.relname
            """;

        private const string ColumnsSql = """
            select a.attrelid::bigint, a.attname::text, pg_catalog.format_type(a.atttypid, a.atttypmod), not a.attnotnull,
                   pg_catalog.pg_get_expr(d.adbin, d.adrelid), a.attidentity <> '', a.attgenerated <> '',
                   pg_catalog.col_description(a.attrelid, a.attnum), t.typtype = 'e'
            from pg_catalog.pg_attribute a
            join pg_catalog.pg_type t on t.oid = a.atttypid
            left join pg_catalog.pg_attrdef d on d.adrelid = a.attrelid and d.adnum = a.attnum
            where a.attnum > 0 and not a.attisdropped and a.attrelid::bigint = any(@oids)
            order by a.attrelid, a.attnum
            """;

        private const string ConstraintsSql = """
            select con.conrelid::bigint, con.conname::text, con.contype::text,
                   array(select a.attname::text from unnest(con.conkey) with ordinality k(n, o)
                         join pg_catalog.pg_attribute a on a.attrelid = con.conrelid and a.attnum = k.n order by k.o),
                   rn.nspname::text, rc.relname::text,
                   array(select a.attname::text from unnest(con.confkey) with ordinality k(n, o)
                         join pg_catalog.pg_attribute a on a.attrelid = con.confrelid and a.attnum = k.n order by k.o),
                   con.confdeltype::text
            from pg_catalog.pg_constraint con
            left join pg_catalog.pg_class rc on rc.oid = con.confrelid
            left join pg_catalog.pg_namespace rn on rn.oid = rc.relnamespace
            where con.contype in ('p', 'u', 'f') and con.conrelid::bigint = any(@oids)
            order by con.conrelid, con.conname
            """;

        // Kısıt olmayan tekil index'ler (EF HasIndex().IsUnique() bunları üretir; kısmi olabilir)
        private const string UniqueIndexesSql = """
            select i.indrelid::bigint, ic.relname::text,
                   array(select a.attname::text from unnest(i.indkey::int2[]) with ordinality k(n, o)
                         join pg_catalog.pg_attribute a on a.attrelid = i.indrelid and a.attnum = k.n order by k.o),
                   pg_catalog.pg_get_expr(i.indpred, i.indrelid), i.indexprs is not null
            from pg_catalog.pg_index i
            join pg_catalog.pg_class ic on ic.oid = i.indexrelid
            where i.indisunique and not i.indisprimary and i.indrelid::bigint = any(@oids)
              and not exists (select 1 from pg_catalog.pg_constraint c where c.conindid = i.indexrelid)
            order by i.indrelid, ic.relname
            """;

        public static DbCatalog Read(string connectionString)
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            var tables = new Dictionary<long, TableBuilder>();
            using (var cmd = new NpgsqlCommand(TablesSql, connection))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                    tables[r.GetInt64(0)] = new TableBuilder(r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3));
            }

            var oids = tables.Keys.ToArray();
            using (var cmd = new NpgsqlCommand(ColumnsSql, connection))
            {
                cmd.Parameters.AddWithValue("oids", oids);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    tables[r.GetInt64(0)].Columns.Add(new DbColumn(
                        Name: r.GetString(1),
                        DataType: r.GetString(2),
                        Nullable: r.GetBoolean(3),
                        Default: r.IsDBNull(4) ? null : r.GetString(4),
                        Identity: r.GetBoolean(5),
                        Generated: r.GetBoolean(6),
                        Comment: r.IsDBNull(7) ? null : r.GetString(7),
                        IsEnum: r.GetBoolean(8)));
                }
            }

            using (var cmd = new NpgsqlCommand(ConstraintsSql, connection))
            {
                cmd.Parameters.AddWithValue("oids", oids);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var table = tables[r.GetInt64(0)];
                    var name = r.GetString(1);
                    var columns = r.GetFieldValue<string[]>(3);
                    switch (r.GetString(2))
                    {
                        case "p":
                            table.PrimaryKey.AddRange(columns);
                            break;
                        case "u":
                            table.UniqueKeys.Add(new DbUniqueKey(name, columns));
                            break;
                        case "f":
                            table.ForeignKeys.Add(new DbForeignKey(name, columns, r.GetString(4), r.GetString(5),
                                r.GetFieldValue<string[]>(6), OnDelete(r.GetString(7))));
                            break;
                    }
                }
            }

            using (var cmd = new NpgsqlCommand(UniqueIndexesSql, connection))
            {
                cmd.Parameters.AddWithValue("oids", oids);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    tables[r.GetInt64(0)].UniqueKeys.Add(new DbUniqueKey(r.GetString(1), r.GetFieldValue<string[]>(2),
                        r.IsDBNull(3) ? null : r.GetString(3), r.GetBoolean(4)));
                }
            }

            return new DbCatalog(tables.Values.Select(t => t.Build()).ToList());
        }

        /// <summary>Bağlantı dizesinin parolasız özeti (çıktıda gösterilir).</summary>
        public static string Describe(string connectionString)
        {
            try
            {
                var b = new NpgsqlConnectionStringBuilder(connectionString);
                return $"{b.Host}{(b.Port != NpgsqlConnection.DefaultPort ? ":" + b.Port : "")}/{b.Database}";
            }
            catch (ArgumentException)
            {
                return "(bağlantı dizesi okunamadı)";
            }
        }

        private static string OnDelete(string code) => code switch
        {
            "r" => "restrict",
            "c" => "cascade",
            "n" => "setnull",
            "d" => "setdefault",
            _ => "noaction"
        };

        private sealed class TableBuilder(string schema, string name, string? comment)
        {
            public List<DbColumn> Columns { get; } = [];
            public List<string> PrimaryKey { get; } = [];
            public List<DbForeignKey> ForeignKeys { get; } = [];
            public List<DbUniqueKey> UniqueKeys { get; } = [];

            public DbTable Build() => new(schema, name, Columns, PrimaryKey, ForeignKeys, UniqueKeys, comment);
        }
    }
}
