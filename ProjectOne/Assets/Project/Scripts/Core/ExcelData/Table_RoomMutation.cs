using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_RoomMutation
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public RoomMutationEffect EffectType { get; set; } = RoomMutationEffect.None;
            public StatDetail StatDetailID { get; set; } = StatDetail.None;
            public float Value { get; set; } = 0f;
        }

        public const string Filename = "edt_roommutation.bytes";
        public const TableType Type = TableType.TableRoomMutation;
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
                row.EffectType = (RoomMutationEffect)reader.ReadInt32();
                row.StatDetailID = (StatDetail)reader.ReadInt32();
                row.Value = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
