using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_CodexCompletion
    {
        public class Row {
            public int ID { get; set; } = 0;
            public CodexCategory Category { get; set; } = CodexCategory.None;
            public int GroupID { get; set; } = 0;
            public Option Opt1_ID { get; set; } = Option.None;
            public float Opt1_Val { get; set; } = 0f;
            public Option Opt2_ID { get; set; } = Option.None;
            public float Opt2_Val { get; set; } = 0f;
        }

        public const string Filename = "edt_codexcompletion.bytes";
        public const TableType Type = TableType.TableCodexCompletion;
        static Dictionary<int, Row> _all = new Dictionary<int, Row>();

        public static Row Get( int id )
        {
            Row row = null;
            _all.TryGetValue( id, out row );
            return row;
        }

        public static Dictionary<int, Row> All()
        {
            return _all;
        }

        public static bool _parser( BinaryReader reader, ref string error )
        {
            try {
                Row row = new Row();
                row.ID = reader.ReadInt32();
                row.Category = (CodexCategory)reader.ReadInt32();
                row.GroupID = reader.ReadInt32();
                row.Opt1_ID = (Option)reader.ReadInt32();
                row.Opt1_Val = reader.ReadSingle();
                row.Opt2_ID = (Option)reader.ReadInt32();
                row.Opt2_Val = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
