using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Localization
    {
        public class Row {
            public Localization ID { get; set; } = Localization.None;
            public string Ko { get; set; } = string.Empty;
            public string Ja { get; set; } = string.Empty;
            public string En { get; set; } = string.Empty;
        }

        public const string Filename = "edt_localization.bytes";
        public const TableType Type = TableType.TableLocalization;
        static Dictionary<Localization, Row> _all = new Dictionary<Localization, Row>();

        public static Row Get( Localization id )
        {
            Row row = null;
            _all.TryGetValue( id, out row );
            return row;
        }

        public static Dictionary<Localization, Row> All()
        {
            return _all;
        }

        public static bool _parser( BinaryReader reader, ref string error )
        {
            try {
                Row row = new Row();
                row.ID = (Localization)reader.ReadInt32();
                row.Ko = reader.ReadString();
                row.Ja = reader.ReadString();
                row.En = reader.ReadString();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
