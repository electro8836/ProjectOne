using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_CodexCategory
    {
        public class Row {
            public CodexCategory ID { get; set; } = CodexCategory.None;
            public Localization Name { get; set; } = Localization.None;
            public int RegisterRewardGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_codexcategory.bytes";
        public const TableType Type = TableType.TableCodexCategory;
        static Dictionary<CodexCategory, Row> _all = new Dictionary<CodexCategory, Row>();

        public static Row Get( CodexCategory id )
        {
            Row row = null;
            _all.TryGetValue( id, out row );
            return row;
        }

        public static Dictionary<CodexCategory, Row> All()
        {
            return _all;
        }

        public static bool _parser( BinaryReader reader, ref string error )
        {
            try {
                Row row = new Row();
                row.ID = (CodexCategory)reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.RegisterRewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
