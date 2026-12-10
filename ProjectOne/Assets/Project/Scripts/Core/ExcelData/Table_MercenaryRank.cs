using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_MercenaryRank
    {
        public class Row {
            public int ID { get; set; } = 0;
            public string Name { get; set; } = string.Empty;
            public string Icon { get; set; } = string.Empty;
            public Option Opt1_ID { get; set; } = Option.None;
            public float Opt1_Val { get; set; } = 0f;
            public Option Opt2_ID { get; set; } = Option.None;
            public float Opt2_Val { get; set; } = 0f;
            public int ContractSlot { get; set; } = 0;
            public int AcceptLimit { get; set; } = 0;
            public int SkillSlot { get; set; } = 0;
        }

        public const string Filename = "edt_mercenaryrank.bytes";
        public const TableType Type = TableType.TableMercenaryRank;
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
                row.Name = reader.ReadString();
                row.Icon = reader.ReadString();
                row.Opt1_ID = (Option)reader.ReadInt32();
                row.Opt1_Val = reader.ReadSingle();
                row.Opt2_ID = (Option)reader.ReadInt32();
                row.Opt2_Val = reader.ReadSingle();
                row.ContractSlot = reader.ReadInt32();
                row.AcceptLimit = reader.ReadInt32();
                row.SkillSlot = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
