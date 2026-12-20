using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Field
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int WorldID { get; set; } = 0;
            public int Order { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public int RoomSpacing { get; set; } = 0;
            public int CompleteRewardGroupID { get; set; } = 0;
            public int ContractRewardGroup { get; set; } = 0;
            public int BountyEquipRewardGroup { get; set; } = 0;
            public int FloorBoundRewardGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_field.bytes";
        public const TableType Type = TableType.TableField;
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
                row.WorldID = reader.ReadInt32();
                row.Order = reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.RoomSpacing = reader.ReadInt32();
                row.CompleteRewardGroupID = reader.ReadInt32();
                row.ContractRewardGroup = reader.ReadInt32();
                row.BountyEquipRewardGroup = reader.ReadInt32();
                row.FloorBoundRewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
