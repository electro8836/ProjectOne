using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Costume
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public Localization Acquisition { get; set; } = Localization.None;
            public CostumeType CostumeType { get; set; } = CostumeType.None;
            public WeaponShape WeaponShape { get; set; } = WeaponShape.None;
            public string SetAddress { get; set; } = string.Empty;
            public bool IsDefault { get; set; } = false;
            public Currency CostCurrencyType { get; set; } = Currency.None;
            public int CostValue { get; set; } = 0;
        }

        public const string Filename = "edt_costume.bytes";
        public const TableType Type = TableType.TableCostume;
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
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.Acquisition = (Localization)reader.ReadInt32();
                row.CostumeType = (CostumeType)reader.ReadInt32();
                row.WeaponShape = (WeaponShape)reader.ReadInt32();
                row.SetAddress = reader.ReadString();
                row.IsDefault = reader.ReadBoolean();
                row.CostCurrencyType = (Currency)reader.ReadInt32();
                row.CostValue = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
