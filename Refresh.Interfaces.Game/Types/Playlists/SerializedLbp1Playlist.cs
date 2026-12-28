using System.Xml.Serialization;
using Refresh.Core.Types.Data;
using Refresh.Database.Models;
using Refresh.Database.Query;

namespace Refresh.Interfaces.Game.Types.Playlists;

#nullable disable

[XmlType("playlist")]
[XmlRoot("playlist")]
public class SerializedLbp1Playlist : IDataConvertableFrom<SerializedLbp1Playlist, Database.Models.Playlists.GamePlaylist>, ISerializedCreatePlaylistInfo
{
    [XmlElement("id")]
    public int Id { get; set; }
    
    [XmlElement("name")]
    public string Name { get; set; } = "";
    [XmlElement("description")]
    public string Description { get; set; } = "";
    [XmlElement("icon")]
    public string Icon { get; set; } = "0";
    
    [XmlElement("location")]
    public GameLocation Location { get; set; }
    
    #nullable enable

    public static SerializedLbp1Playlist? FromOld(Database.Models.Playlists.GamePlaylist? old, DataContext dataContext)
    {
        if (old == null) 
            return null;
        
        return new SerializedLbp1Playlist
        {
            Id = old.PlaylistId,
            Name = old.Name,
            Description = old.Description,
            Icon = dataContext.GetIconFromHash(old.IconHash),
            Location = new GameLocation(old.LocationX, old.LocationY),
        };
    }

    public static IEnumerable<SerializedLbp1Playlist> FromOldList(IEnumerable<Database.Models.Playlists.GamePlaylist> oldList, DataContext dataContext)
        => oldList.Select(p => FromOld(p, dataContext)!);
}