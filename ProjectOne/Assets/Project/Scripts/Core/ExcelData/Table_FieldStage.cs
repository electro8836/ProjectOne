using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_FieldStage
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int FieldID { get; set; } = 0;
            public int Stage { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int GaugeMax { get; set; } = 0;
            public int NormalGauge { get; set; } = 0;
            public int EliteGauge { get; set; } = 0;
            public int RewardGroupID { get; set; } = 0;
            public PathSide ForwardA { get; set; } = PathSide.None;
            public PathSide ForwardB { get; set; } = PathSide.None;
        }

        public const string Filename = "edt_fieldstage.bytes";
        public const TableType Type = TableType.TableFieldStage;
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
                row.FieldID = reader.ReadInt32();
                row.Stage = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.GaugeMax = reader.ReadInt32();
                row.NormalGauge = reader.ReadInt32();
                row.EliteGauge = reader.ReadInt32();
                row.RewardGroupID = reader.ReadInt32();
                row.ForwardA = (PathSide)reader.ReadInt32();
                row.ForwardB = (PathSide)reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
