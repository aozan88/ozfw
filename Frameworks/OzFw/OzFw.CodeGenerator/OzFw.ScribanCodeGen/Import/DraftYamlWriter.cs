using System.Text;
using System.Text.RegularExpressions;
using OzFw.ScribanCodeGen.Model;

namespace OzFw.ScribanCodeGen.Import
{
    /// <summary>
    /// İçe aktarılan modülü YamlModelReader'ın okuduğu biçimde taslak YAML olarak yazar. Notlar yorum satırı olur;
    /// alanlar kısa yazımla (<c>kod: string(20)!</c>), kolon adı/açıklama/onDelete gerekiyorsa eşleme yazımıyla verilir.
    /// </summary>
    public static class DraftYamlWriter
    {
        private static readonly Regex Plain = new(@"^[\p{L}_][\p{L}\p{Nd}_]*$", RegexOptions.Compiled);

        public static string Write(ImportedModule module, string source)
        {
            var model = module.Model;
            var sb = new StringBuilder();
            sb.AppendLine($"# Taslak model: '{module.Schema}' şemasından okundu ({source}).");
            sb.AppendLine("# Kod üretmeden önce gözden geçirin: kind tahminleri, UYARI satırları, durumlar/komutlar, izinler.");
            sb.AppendLine("# Şemada olmayan bilgiler (states, commands, events, queries, permissions) elle eklenir. Bkz. docs/codegen.md");
            foreach (var note in module.Notes)
                sb.AppendLine("# " + note);

            sb.AppendLine($"module: {model.Module}");
            if (model.DbSchema != null)
                sb.AppendLine($"schema: {Quote(model.DbSchema)}");
            if (model.NamespaceRoot != null)
                sb.AppendLine($"namespace: {model.NamespaceRoot}");
            if (model.Pack != null)
                sb.AppendLine($"pack: {model.Pack}");
            if (model.DependsOn is { Count: > 0 })
                sb.AppendLine($"dependsOn: [{string.Join(", ", model.DependsOn)}]");

            sb.AppendLine();
            sb.AppendLine("# TODO izinler, ör.:");
            sb.AppendLine("# permissions:");
            sb.AppendLine("#   - tanim.okuma: Tanımları görüntüle");
            sb.AppendLine("#   - tanim.yazma: Tanımları düzenle");
            sb.AppendLine();
            sb.AppendLine("aggregates:");

            var first = true;
            foreach (var entity in model.Entities)
            {
                if (!first)
                    sb.AppendLine();
                first = false;
                Comments(sb, module, entity.Name, "  ");
                sb.AppendLine($"  - name: {entity.Name}");
                EntityBody(sb, module, entity, "    ");
            }
            return sb.ToString();
        }

        private static void EntityBody(StringBuilder sb, ImportedModule module, EntityModel entity, string indent)
        {
            if (entity.Kind != null && entity.Kind != EntityKinds.Tanim)
                sb.AppendLine($"{indent}kind: {entity.Kind}");
            if (entity.Table != null)
                sb.AppendLine($"{indent}table: {Quote(entity.Table)}");
            if (entity.Description != null)
                sb.AppendLine($"{indent}description: {Quote(entity.Description, always: true)}");
            if (entity.Numbering is { } n)
                sb.AppendLine($"{indent}numbering: {{ series: {n.Series}{(n.DateField != null ? ", dateField: " + Key(n.DateField) : "")} }}");

            if (entity.Fields.Count > 0)
            {
                sb.AppendLine($"{indent}fields:");
                foreach (var field in entity.Fields)
                    sb.AppendLine($"{indent}  {Key(field.Name)}: {FieldSpec(entity, field)}");
            }

            if (entity.Unique is { Count: > 0 })
                sb.AppendLine($"{indent}unique: [{string.Join(", ", entity.Unique.Select(u => string.Join("+", u.Split('+').Select(Key))))}]");
            if (entity.Ui?.Display != null)
                sb.AppendLine($"{indent}ui: {{ display: {Key(entity.Ui.Display)} }}");

            if (entity.Lines != null)
            {
                Comments(sb, module, entity.Lines.Name, indent);
                sb.AppendLine($"{indent}lines:");
                sb.AppendLine($"{indent}  name: {entity.Lines.Name}");
                EntityBody(sb, module, entity.Lines, indent + "  ");
            }

            if (entity.Projections is { Count: > 0 })
            {
                sb.AppendLine($"{indent}projections:");
                foreach (var p in entity.Projections)
                {
                    var table = p.Table != null ? $", table: {Quote(p.Table)}" : "";
                    sb.AppendLine($"{indent}  - {p.Name}: {{ by: [{string.Join(", ", p.By.Select(Key))}], sum: [{string.Join(", ", p.Sum.Select(Key))}]{table} }}");
                }
            }
        }

        private static string FieldSpec(EntityModel entity, FieldModel field)
        {
            var relation = entity.Relations.FirstOrDefault(r => r.FkField == field.Name);
            var simple = field.Column == null && field.Description == null && relation?.OnDelete == null;
            if (simple)
            {
                var required = field.Nullable ? "" : "!";
                return field.Ref != null ? $"ref({field.Ref}){required}" : TypeSpec(field) + required;
            }

            var parts = new List<string>();
            if (field.Ref != null)
                parts.Add($"ref: {field.Ref}");
            else
            {
                parts.Add($"type: {Quote(field.Type)}");
                if (field.MaxLength.HasValue) parts.Add($"maxLength: {field.MaxLength}");
                if (field.Precision.HasValue) parts.Add($"precision: {field.Precision}");
                if (field.Scale.HasValue) parts.Add($"scale: {field.Scale}");
            }
            if (!field.Nullable) parts.Add("required: true");
            if (relation?.OnDelete != null) parts.Add($"onDelete: {relation.OnDelete}");
            if (field.Column != null) parts.Add($"column: {Quote(field.Column)}");
            if (field.Description != null) parts.Add($"description: {Quote(field.Description, always: true)}");
            return "{ " + string.Join(", ", parts) + " }";
        }

        /// <summary>Kısa yazım tipi: string(100), decimal(18,4), Guid ... (yalnızca blok bağlamında; virgül güvenli).</summary>
        private static string TypeSpec(FieldModel field) => field.Type switch
        {
            TypeMap.String when field.MaxLength.HasValue => $"string({field.MaxLength})",
            TypeMap.Decimal when field.Precision.HasValue => $"decimal({field.Precision},{field.Scale ?? 0})",
            var t => t
        };

        /// <summary>PascalCase alan adı → camelCase anahtar (okuyucu PascalCase'e geri çevirir; çeviri tutmuyorsa olduğu gibi).</summary>
        private static string Key(string name)
        {
            var camel = char.ToLowerInvariant(name[0]) + name[1..];
            return Naming.ToPascal(camel) == name ? camel : name;
        }

        private static void Comments(StringBuilder sb, ImportedModule module, string entity, string indent)
        {
            if (!module.EntityNotes.TryGetValue(entity, out var notes))
                return;
            foreach (var note in notes)
                sb.AppendLine($"{indent}# {note}");
        }

        private static string Quote(string value, bool always = false)
        {
            if (!always && Plain.IsMatch(value) && value is not ("true" or "false" or "null" or "yes" or "no" or "on" or "off"))
                return value;
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        }
    }
}
