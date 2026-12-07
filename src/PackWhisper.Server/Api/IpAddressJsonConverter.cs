using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PackWhisper.Server.Api;

/// <summary>Serialises <see cref="IPAddress"/> as its text form ("192.168.1.1", "2001:db8::1").</summary>
public sealed class IpAddressJsonConverter : JsonConverter<IPAddress>
{
    public override IPAddress? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() is { } text && IPAddress.TryParse(text, out var ip) ? ip : null;

    public override void Write(Utf8JsonWriter writer, IPAddress value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
