using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_ForgeReforge
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int Tier { get; set; } = 0;
            public int CrystalCount { get; set; } = 0;
            public int ProtectItemID { get; set; } = 0;
            public int ProtectCount { get; set; } = 0;
            public int StoneItemID { get; set; } = 0;
            public int StoneCount { get; set; } = 0;
        }

        public const string Filename = "edt_forgereforge.bytes";
        public const TableType Type = TableType.TableForgeReforge;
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
                row.Tier = reader.ReadInt32();
                row.CrystalCount = reader.ReadInt32();
                row.ProtectItemID = reader.ReadInt32();
                row.ProtectCount = reader.ReadInt32();
                row.StoneItemID = reader.ReadInt32();
                row.StoneCount = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
