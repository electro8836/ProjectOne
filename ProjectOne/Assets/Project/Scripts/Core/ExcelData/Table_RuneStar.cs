using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_RuneStar
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int PromoteStone { get; set; } = 0;
            public int PromoteCount { get; set; } = 0;
            public float ValueScale { get; set; } = 0f;
        }

        public const string Filename = "edt_runestar.bytes";
        public const TableType Type = TableType.TableRuneStar;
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
                row.PromoteStone = reader.ReadInt32();
                row.PromoteCount = reader.ReadInt32();
                row.ValueScale = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
