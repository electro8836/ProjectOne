using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Item
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public ItemMainCategory MainCategory { get; set; } = ItemMainCategory.None;
            public ItemSubCategory SubCategory { get; set; } = ItemSubCategory.None;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public DropTier DropTier { get; set; } = DropTier.None;
            public int MaxStack { get; set; } = 0;
        }

        public const string Filename = "edt_item.bytes";
        public const TableType Type = TableType.TableItem;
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
                row.MainCategory = (ItemMainCategory)reader.ReadInt32();
                row.SubCategory = (ItemSubCategory)reader.ReadInt32();
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.DropTier = (DropTier)reader.ReadInt32();
                row.MaxStack = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
