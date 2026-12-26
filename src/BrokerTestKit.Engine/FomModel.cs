using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lxn.Hla.Fom.Model;
using Lxn.Hla.Fom.Wire;

namespace BrokerTestKit.Engine {
    /// <summary>
    /// Where one addressed field lives inside an attribute's bytes, and how to read it.
    /// This is what replaces the CSV's hand-written <c>datatype</c> column.
    /// </summary>
    public sealed class FieldRef {
        public string AttributePath;
        public string TypeName;
        /// <summary>A <see cref="ValueCodec"/> kind: float64, uint16, string, hex, …</summary>
        public string Kind;
        public int Offset;
        public int Size = -1;         // -1 = variable
        /// <summary>The field's wire type, for callers that need more than its size.</summary>
        public WireType Type;

        /// <summary>The datatype string the codec understands, e.g. "float64@8".</summary>
        public string CodecSpec {
            get {
                var s = Kind;
                if (Kind == "string" && Size > 0) s += ":" + Size.ToString(CultureInfo.InvariantCulture);
                if (Offset != 0) s += "@" + Offset.ToString(CultureInfo.InvariantCulture);
                return s;
            }
        }

        public override string ToString() {
            return AttributePath + " -> " + TypeName + " as " + CodecSpec;
        }
    }

    /// <summary>
    /// The FOM, read as DATA (REQ-09), and asked at runtime where a field lives.
    ///
    /// This is the piece that lets a test say <c>WorldLocation.x</c> and nothing else - no byte
    /// offset, no datatype. The FOM already states both, so the test author should never restate
    /// them.
    ///
    /// Reading the files and laying out the bytes is the shared library's work (Lxn.Hla.Fom and
    /// Lxn.Hla.Fom.Wire). What stays here is this kit's own policy: loose class names, the
    /// <see cref="ValueCodec"/> kinds, and what a sheet may address.
    /// </summary>
    public sealed class FomModel {
        private readonly FomDocument _fom;

        public readonly string SourceFile;
        public readonly string Flavour;      // "OMT (HLA 1.3)" or "FDD (1516-2010)"
        /// <summary>What the library noticed while reading: merge conflicts, undefined datatypes, repairs.</summary>
        public readonly IReadOnlyList<FomDiagnostic> Diagnostics;

        /// <summary>Fully-qualified class name -&gt; attribute -&gt; wire type (inherited included).</summary>
        public readonly Dictionary<string, Dictionary<string, WireType>> Classes =
            new Dictionary<string, Dictionary<string, WireType>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Interaction class name -&gt; parameter -&gt; wire type (inherited included).
        /// Interactions are addressed exactly like object classes everywhere downstream, so one
        /// CSV row can be one entity OR one interaction with no change to the format.
        /// </summary>
        public readonly Dictionary<string, Dictionary<string, WireType>> Interactions =
            new Dictionary<string, Dictionary<string, WireType>>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, FieldRef> _cache =
            new Dictionary<string, FieldRef>(StringComparer.OrdinalIgnoreCase);

        internal FomModel(FomDocument fom, string sourceFile, IReadOnlyList<FomDiagnostic> diagnostics) {
            _fom = fom;
            SourceFile = sourceFile;
            Flavour = FlavourOf(fom.Standard);
            Diagnostics = diagnostics;

            var wire = WireModel.Create(fom);
            WireType type;
            foreach (var c in fom.AllObjectClasses()) {
                var members = NewMembers();
                foreach (var a in c.EffectiveAttributes())
                    if (wire.TryGetMemberType(a.Attribute, out type)) members[a.Attribute.Name] = type;
                Classes[c.QualifiedName] = members;
            }
            foreach (var c in fom.AllInteractionClasses()) {
                var members = NewMembers();
                foreach (var p in c.EffectiveParameters())
                    if (wire.TryGetMemberType(p.Parameter, out type)) members[p.Parameter.Name] = type;
                Interactions[c.QualifiedName] = members;
            }
        }

        private static Dictionary<string, WireType> NewMembers() {
            return new Dictionary<string, WireType>(StringComparer.OrdinalIgnoreCase);
        }

        private static string FlavourOf(FomStandard standard) {
            switch (standard) {
                case FomStandard.Hla13: return "OMT (HLA 1.3)";
                case FomStandard.Ieee1516_2000: return "FDD (1516-2000)";
                case FomStandard.Ieee1516_2010: return "FDD (1516-2010)";
                case FomStandard.Ieee1516_2025: return "FDD (1516-2025)";
                default: return "FOM";
            }
        }

        // -------------------------------------------------------------- lookup ----

        /// <summary>
        /// Find a class by short OR fully-qualified name. FDDs qualify
        /// (<c>HLAobjectRoot.BaseEntity.…</c>), OMTs do not, and test authors should not have to
        /// care which they are looking at.
        /// </summary>
        public Dictionary<string, WireType> FindClass(string className) {
            var key = LookupKey(Classes, className);
            if (key != null) return Classes[key];
            key = LookupKey(Interactions, className);
            return key == null ? null : Interactions[key];
        }

        /// <summary>True when the name refers to an interaction rather than an object class.</summary>
        public bool IsInteraction(string name) {
            return LookupKey(Classes, name) == null && LookupKey(Interactions, name) != null;
        }

        /// <summary>
        /// The name the RTI knows this class by - which is not always the name the FOM file, or
        /// the test author, uses.
        ///
        /// An OMT stores classes WITHOUT the root
        /// (<c>BaseEntity.PhysicalEntity.Platform.GroundVehicle</c>) while the HLA 1.3 RTI still
        /// wants <c>ObjectRoot.</c> in front. So a CSV saying "GroundVehicle" has to become two
        /// different strings depending on which side it is going to, and getting that wrong shows
        /// up as NameNotFound - or worse, as a federate that joins and then sees nothing.
        ///
        /// Returns null when the FOM does not define the name at all.
        /// </summary>
        public string RtiClassName(string classOrInteraction) {
            var key = LookupKey(Classes, classOrInteraction);
            FomObjectClass c;
            if (key != null) return _fom.TryGetObjectClass(key, out c) ? c.GetRtiName(_fom.Standard) : key;

            key = LookupKey(Interactions, classOrInteraction);
            FomInteractionClass i;
            return key != null && _fom.TryGetInteractionClass(key, out i) ? i.GetRtiName(_fom.Standard) : key;
        }

        /// <summary>The stored spelling of a name: exact, else by last path segment, else by any suffix.</summary>
        private static string LookupKey(Dictionary<string, Dictionary<string, WireType>> table, string className) {
            if (string.IsNullOrEmpty(className)) return null;
            if (table.ContainsKey(className)) {
                foreach (var key in table.Keys)                 // recover the stored spelling
                    if (string.Equals(key, className, StringComparison.OrdinalIgnoreCase)) return key;
            }
            // A name with no dot matches whole last segments only, so this covers both cases.
            foreach (var key in table.Keys)
                if (key.EndsWith("." + className, StringComparison.OrdinalIgnoreCase)) return key;
            return null;
        }

        public string[] AttributesOf(string className) {
            var attrs = FindClass(className);
            if (attrs == null) return new string[0];
            var a = new string[attrs.Count];
            attrs.Keys.CopyTo(a, 0);
            Array.Sort(a, StringComparer.OrdinalIgnoreCase);
            return a;
        }

        /// <summary>
        /// Resolve "WorldLocation.x" on a class to a concrete (offset, size, kind).
        /// Returns null - with a reason - when the FOM does not define it, which is a far better
        /// outcome than silently comparing the wrong bytes.
        /// </summary>
        public FieldRef Resolve(string className, string attributePath, out string error) {
            return Resolve(className, attributePath, null, out error);
        }

        /// <param name="variants">
        /// Attribute path -&gt; chosen alternative, e.g. {"Spatial": "DRM_FPW"}. A variant has no
        /// fixed layout until one is named, so without this a path that descends into one cannot
        /// be resolved at all.
        /// </param>
        public FieldRef Resolve(string className, string attributePath,
                                IDictionary<string, string> variants, out string error) {
            error = null;
            var path = attributePath ?? "";
            var choices = ChoicesOf(variants);
            var key = className + "|" + path + "|" + choices;
            FieldRef hit;
            if (_cache.TryGetValue(key, out hit)) return hit;

            var attrs = FindClass(className);
            if (attrs == null) { error = "class '" + className + "' is not in " + Describe(); return null; }

            var root = RootOf(path);
            WireType type;
            if (!attrs.TryGetValue(root, out type)) {
                error = "attribute '" + root + "' is not defined on class '" + className +
                        "' in " + Describe();
                return null;
            }

            error = WhyNotWritable(type, root, path, choices);
            if (error != null) return null;

            WireFieldLocation location;
            WireFinding finding;
            if (!type.TryResolvePath(root, IsWholeText(type, root, path) ? root : path, choices,
                                     out location, out finding)) {
                error = finding.Kind == WireFindingKind.VariantChoiceRequired
                    ? "'" + finding.FieldPath + "' is a variant record, so the sheet has to say which " +
                      "alternative it means - add \"# variant: " + finding.FieldPath + "=<one of " +
                      string.Join(", ", finding.Choices) + ">\""
                    : finding.Message;
                return null;
            }

            var reference = new FieldRef {
                AttributePath = attributePath,
                TypeName = location.Type.Name,
                Offset = location.Offset,
                Size = location.Type.FixedSize ?? -1,
                Kind = KindOf(location.Type),
                Type = location.Type,
            };
            _cache[key] = reference;
            return reference;
        }

        public FieldRef Resolve(string className, string attributePath,
                                IDictionary<string, string> variants) {
            string ignored;
            return Resolve(className, attributePath, variants, out ignored);
        }

        /// <summary>
        /// Byte size of a WHOLE attribute as it goes on the wire, or -1 when the FOM cannot fix
        /// one (a variable-length array, or a variant with no alternative named).
        ///
        /// <see cref="Resolve(string, string, IDictionary{string, string}, out string)"/> answers
        /// for a FIELD; this answers for the attribute that contains it, which is what a publisher
        /// needs when a sheet fills only some of its sub-fields.
        /// </summary>
        public int AttributeWireSize(string className, string attribute,
                                     IDictionary<string, string> variants) {
            var members = FindClass(className);
            WireType type;
            if (members == null || string.IsNullOrEmpty(attribute) ||
                !members.TryGetValue(attribute, out type)) return -1;

            int size;
            WireFinding ignored;
            return type.TryGetEncodedSize(attribute, ChoicesOf(variants), out size, out ignored) ? size : -1;
        }

        private static WireChoices ChoicesOf(IDictionary<string, string> variants) {
            return variants == null ? WireChoices.Empty : WireChoices.FromAlternatives(variants);
        }

        /// <summary>The attribute a path starts at: the text before the first '.' or '['.</summary>
        private static string RootOf(string path) {
            var end = path.IndexOfAny(new[] { '.', '[' });
            return end < 0 ? path : path.Substring(0, end);
        }

        /// <summary>
        /// HLA 1.3 wraps an object ID in a record of one string (<c>RTIObjectIdStruct.ID</c>), which
        /// the library reads as the string it is. A sheet may also name the inner field.
        /// </summary>
        private static bool IsWholeText(WireType type, string root, string path) {
            var record = type is WireStringType ? type.DataType as FixedRecordDataType : null;
            return record != null && record.Fields.Count == 1 &&
                   string.Equals(path, root + "." + record.Fields[0].Name, StringComparison.OrdinalIgnoreCase);
        }

        public string Describe() {
            return Flavour + " '" + (SourceFile ?? "?") + "'";
        }

        // ------------------------------------------------- what a sheet may address --

        /// <summary>
        /// Why this kit cannot publish single fields at this path, or null when it can.
        ///
        /// The library knows where these fields are. But a sheet's cells are merged by offset and
        /// nothing writes the bytes between them, so an element count or a payload size would go
        /// out as zero and the far side would mis-read the value. Refused out loud instead.
        /// </summary>
        private static string WhyNotWritable(WireType type, string root, string path, WireChoices choices) {
            for (int i = path.IndexOfAny(Separators); i >= 0; i = path.IndexOfAny(Separators, i + 1)) {
                WireFieldLocation parent;
                WireFinding ignored;
                if (!type.TryResolvePath(root, path.Substring(0, i), choices, out parent, out ignored)) continue;

                string why;
                int elementSize;
                if (path[i] == '[' && !ArrayIndexable(parent.Type, out elementSize, out why)) return why;
                if (path[i] == '.' && StatesPayloadSize(parent.Type))
                    return "'" + parent.Type.Name + "' states the size of its payload as part of the value " +
                           "and this kit does not synthesise it, so it stays hex";
            }
            return null;
        }

        private static readonly char[] Separators = { '.', '[' };

        /// <summary>True for a variant that carries its payload's size as part of the value.</summary>
        public static bool StatesPayloadSize(WireType type) {
            var variant = type.DataType as VariantRecordDataType;
            return variant != null && string.Equals((variant.Encoding ?? "").Trim(), "RPRextendedVariantRecord",
                                                    StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether a sheet may address this array element by element, and why not when it may not.
        /// It needs a fixed element size, and an encoding this kit can PUBLISH: an
        /// HLAvariableArray's element count is not synthesised.
        /// </summary>
        public static bool ArrayIndexable(WireType type, out int elementSize, out string why) {
            elementSize = -1;
            why = null;

            var array = type as WireArrayType;
            if (array == null) { why = "'" + type.Name + "' is not an array, so it cannot be indexed"; return false; }

            if (array.Layout == WireArrayLayout.VariableCounted) {
                why = "'" + array.Name + "' is an HLAvariableArray - its 4-byte element count is " +
                      "part of the value and this kit does not synthesise it yet, so it stays hex";
                return false;
            }
            if (array is WireStringType) {
                why = "'" + array.Name + "' is text, so it is filled in as one value";
                return false;
            }
            if (array.Layout == WireArrayLayout.PaddingToBoundary) {
                why = "'" + array.Name + "' is padding, so it has no elements to address";
                return false;
            }
            if (!array.ElementStride.HasValue) {
                why = "element type '" + array.ElementType.Name + "' of '" + array.Name +
                      "' has no fixed size, so element offsets cannot be computed";
                return false;
            }

            elementSize = array.ElementType.FixedSize.Value;
            return true;
        }

        /// <summary>
        /// The enumerators a sheet can choose for a variant, sorted; empty for any other type and
        /// for a variant whose fields cannot be published one by one.
        /// </summary>
        public static List<string> AlternativesOf(WireType type) {
            var menu = new List<string>();
            var variant = type as WireVariantType;
            if (variant == null || StatesPayloadSize(variant)) return menu;
            foreach (var a in variant.Alternatives)
                if (a.Type != null) menu.AddRange(a.EnumeratorNames);
            menu.Sort(StringComparer.OrdinalIgnoreCase);
            return menu;
        }

        // ------------------------------------------------------------------- kind --

        /// <summary>Map a wire type onto a <see cref="ValueCodec"/> kind.</summary>
        public static string KindOf(WireType type) {
            if (type is WireStringType || IsHla13Text(type)) return "string";

            var array = type as WireArrayType;
            if (array != null) return IsOctetCharacter(array.ElementType) ? "string" : "hex";
            if (IsOctetCharacter(type)) return "string";

            var enumeration = type as WireEnumType;
            var scalar = enumeration != null ? enumeration.Representation : type as WireScalarType;
            var kind = scalar == null ? null : NumericKindOf(scalar);

            // Structs and anything unresolved compare as raw bytes - never wrong, just strict.
            return kind != null && ValueCodec.IsNumeric(kind) ? kind : "hex";
        }

        /// <summary>
        /// The HLA 1.3 OMT's own <c>string</c>. No standard says how it is encoded, so the library
        /// leaves it unresolved; this kit sends the bare characters.
        /// </summary>
        private static bool IsHla13Text(WireType type) {
            return type is WireUnresolvedType && string.Equals(type.Name, "string", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOctetCharacter(WireType type) {
            var scalar = type as WireScalarType;
            return scalar != null && scalar.PrimitiveKind == PrimitiveKind.Character && scalar.FixedSize == 1;
        }

        private static string NumericKindOf(WireScalarType scalar) {
            var bits = (8 * scalar.FixedSize.Value).ToString(CultureInfo.InvariantCulture);
            switch (scalar.PrimitiveKind) {
                case PrimitiveKind.FloatingPoint: return "float" + bits;
                case PrimitiveKind.SignedInteger: return "int" + bits;
                case PrimitiveKind.UnsignedInteger:
                case PrimitiveKind.Octet:
                case PrimitiveKind.Boolean: return "uint" + bits;
                default: return null;
            }
        }

        /// <summary>
        /// The shape of a type on the wire, without its names: "uint8", "float64*3", "text". Two
        /// FOMs that spell a type differently (OMT <c>boolean</c>, RPR 2.0 <c>RPRboolean</c>) but
        /// lay out the same bytes get the same signature, which is what lets
        /// <see cref="FomDiff"/> tell a rename from a real change.
        ///
        /// Looser than the library's own <see cref="WireType.Signature"/> on purpose: records are
        /// inlined and an enumeration equals its representation, because the two sides of a
        /// crossing model the same bytes differently.
        /// </summary>
        public static string WireSignature(WireType type) {
            var tokens = new List<string>();
            Flatten(type, tokens);
            // run-length for reading: "uint8*12" rather than twelve uint8s
            var sb = new StringBuilder();
            for (int i = 0; i < tokens.Count;) {
                int j = i;
                while (j < tokens.Count && tokens[j] == tokens[i]) j++;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(tokens[i]);
                if (j - i > 1) sb.Append('*').Append((j - i).ToString(CultureInfo.InvariantCulture));
                i = j;
            }
            return sb.ToString();
        }

        private const int MaxTokens = 4096;

        private static void Flatten(WireType type, List<string> outp) {
            if (outp.Count > MaxTokens) { outp.Add("..."); return; }

            var record = type as WireRecordType;
            if (record != null) {
                foreach (var f in record.Fields) Flatten(f.Type, outp);
                return;
            }

            var array = type as WireArrayType;
            if (array != null) { FlattenArray(array, outp); return; }

            var variant = type as WireVariantType;
            if (variant != null) {
                outp.Add("variant<" + WireSignature(variant.DiscriminantType) + "|" +
                         AlternativesOf(variant).Count.ToString(CultureInfo.InvariantCulture) + ">");
                return;
            }

            if (IsHla13Text(type)) { outp.Add("text"); return; }

            var kind = KindOf(type);
            outp.Add(kind == "string" ? "char" : kind == "hex" ? "?" + type.Name : kind);
        }

        private static void FlattenArray(WireArrayType array, List<string> outp) {
            var element = new List<string>();
            Flatten(array.ElementType, element);
            if (array.FixedCount.HasValue && (long)array.FixedCount.Value * element.Count <= MaxTokens) {
                for (int i = 0; i < array.FixedCount.Value; i++) outp.AddRange(element);
                return;
            }
            var shape = string.Join(",", element.ToArray());
            var counted = array.Layout == WireArrayLayout.VariableCounted ? "#" : "";
            outp.Add(shape == "char" ? "text" + counted : "[" + shape + "]*" + counted);
        }

        // ------------------------------------------------------------- summary ---

        public string Summary() {
            var sb = new StringBuilder();
            sb.Append(Describe()).Append(": ")
              .Append(Classes.Count).Append(" classes, ")
              .Append(Interactions.Count).Append(" interactions, ")
              .Append(DataTypeCount).Append(" datatypes");
            return sb.ToString();
        }

        public int DataTypeCount { get { return _fom.DataTypes.AllDataTypes().Count; } }
    }
}
