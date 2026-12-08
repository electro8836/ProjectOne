using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Contract
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int Grade { get; set; } = 0;
            public ContractTargetType TargetType { get; set; } = ContractTargetType.None;
            public int TargetCount { get; set; } = 0;
            public int RewardGroupID { get; set; } = 0;
            public int Weight { get; set; } = 0;
        }

        public const string Filename = "edt_contract.bytes";
        public const TableType Type = TableType.TableContract;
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
                row.Grade = reader.ReadInt32();
                row.TargetType = (ContractTargetType)reader.ReadInt32();
                row.TargetCount = reader.ReadInt32();
                row.RewardGroupID = reader.ReadInt32();
                row.Weight = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
