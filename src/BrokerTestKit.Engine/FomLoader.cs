using System;
using System.Collections.Generic;
using System.IO;
using Lxn.Hla.Fom.Model;

namespace BrokerTestKit.Engine {
    /// <summary>
    /// Loads FOM files with the shared library (<see cref="Lxn.Hla.Fom.FomLoader"/>) under this
    /// kit's rules: datatypes are required, and a FOM that did not read cleanly is an error here
    /// rather than a diagnostic nobody looks at.
    /// </summary>
    public static class FomLoader {
        /// <param name="paths">One HLA 1.3 .omt/.dif, or the FDD .xml and its modules in join order.</param>
        public static FomModel Load(params string[] paths) {
            var xml = new List<string>();
            string omt = null;

            foreach (var p in paths) {
                if (string.IsNullOrEmpty(p)) continue;
                var ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext == ".omt" || ext == ".dif") omt = p;
                else if (ext == ".xml") xml.Add(p);
                else if (ext == ".fed")
                    throw new NotSupportedException(
                        "a .fed carries NO datatypes - supply the matching .omt as well (REQ-01): " + p);
            }

            if (omt != null && xml.Count > 0)
                throw new NotSupportedException("supply either an .omt (HLA 1.3) or FDD .xml files, not both");
            if (omt != null) xml.Add(omt);
            if (xml.Count == 0) throw new ArgumentException("no FOM file supplied");

            return Read(xml);
        }

        private static FomModel Read(List<string> files) {
            foreach (var f in files)
                if (!File.Exists(f)) throw new FileNotFoundException("FOM not found: " + f, f);

            var result = Lxn.Hla.Fom.FomLoader.Load(files);
            if (result.HasErrors) {
                var errors = new List<string>();
                foreach (var d in result.Diagnostics)
                    if (d.Severity == DiagnosticSeverity.Error) errors.Add(d.ToString());
                throw new InvalidDataException(string.Join(Environment.NewLine, errors.ToArray()));
            }

            var names = files.ConvertAll(f => Path.GetFileName(f));
            return new FomModel(result.Document, string.Join(" + ", names.ToArray()), result.Diagnostics);
        }
    }
}
