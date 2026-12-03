using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// A stock section written as a list of centers, or as one object for one center; written back as a list, the shape
// get_product shows.
public class StockProductSectionConverter : JsonConverter<StockProductSection>
{
    public override StockProductSection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var section = AbstractTypeFactory<StockProductSection>.TryCreateInstance();

        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                section.Centers = [JsonSerializer.Deserialize<StockSectionEntry>(ref reader, options)];
                break;
            case JsonTokenType.StartArray:
                section.Centers = JsonSerializer.Deserialize<List<StockSectionEntry>>(ref reader, options) ?? [];
                break;
            default:
                throw new JsonException("Stock is a list of objects, one per fulfillment center: [ { \"quantity\": 60 } ].");
        }

        return section;
    }

    public override void Write(Utf8JsonWriter writer, StockProductSection value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);

        JsonSerializer.Serialize(writer, value.Centers ?? [], options);
    }
}
