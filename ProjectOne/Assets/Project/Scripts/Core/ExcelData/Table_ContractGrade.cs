using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_ContractGrade
    {
        public class Row {
            public int ID { get; set; } = 0;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public int RewardRatio { get; set; } = 0;
            public int Merit { get; set; } = 0;
            public int BountyTraits { get; set; } = 0;
            public int BountyLevel { get; set; } = 0;
            public bool BountyEquip { get; set; } = false;
            public int BonusRewardGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_contractgrade.bytes";
        public const TableType Type = TableType.TableContractGrade;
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
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.RewardRatio = reader.ReadInt32();
                row.Merit = reader.ReadInt32();
                row.BountyTraits = reader.ReadInt32();
                row.BountyLevel = reader.ReadInt32();
                row.BountyEquip = reader.ReadBoolean();
                row.BonusRewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
