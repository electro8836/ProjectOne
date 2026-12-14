using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_WorldBossMultiplier
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public int StoneCost { get; set; } = 0;
            public float HpRate { get; set; } = 0f;
            public float AtkRate { get; set; } = 0f;
            public int TimeLimit { get; set; } = 0;
        }

        public const string Filename = "edt_worldbossmultiplier.bytes";
        public const TableType Type = TableType.TableWorldBossMultiplier;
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
                row.StoneCost = reader.ReadInt32();
                row.HpRate = reader.ReadSingle();
                row.AtkRate = reader.ReadSingle();
                row.TimeLimit = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
