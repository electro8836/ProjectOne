using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Map
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public MapType MapType { get; set; } = MapType.None;
            public string MapPrefab { get; set; } = string.Empty;
            public string BGM { get; set; } = string.Empty;
        }

        public const string Filename = "edt_map.bytes";
        public const TableType Type = TableType.TableMap;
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
                row.Name = (Localization)reader.ReadInt32();
                row.Desc = (Localization)reader.ReadInt32();
                row.Icon = reader.ReadString();
                row.MapType = (MapType)reader.ReadInt32();
                row.MapPrefab = reader.ReadString();
                row.BGM = reader.ReadString();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
