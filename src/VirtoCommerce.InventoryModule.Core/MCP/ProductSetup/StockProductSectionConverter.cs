using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// A stock section written as a list of centers, or as one object for one center; written back as a list, the shape
// get_product shows. Each entry is read as the type AbstractTypeFactory<StockSectionEntry> creates, so a solution's own entry
// type gets its fields.
public class StockProductSectionConverter : JsonConverter<StockProductSection>
{
    public override StockProductSection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var section = AbstractTypeFactory<StockProductSection>.TryCreateInstance();
        var entryType = AbstractTypeFactory<StockSectionEntry>.TryCreateInstance().GetType();

        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                section.Centers = [(StockSectionEntry)JsonSerializer.Deserialize(ref reader, entryType, options)];
                break;
            case JsonTokenType.StartArray:
                section.Centers = ReadList(ref reader, entryType, options);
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

    // The list is read whole, not entry by entry, so a refusal names the entry's place in it.
    private static List<StockSectionEntry> ReadList(ref Utf8JsonReader reader, Type entryType, JsonSerializerOptions options)
    {
        var entries = (IEnumerable)JsonSerializer.Deserialize(ref reader, typeof(List<>).MakeGenericType(entryType), options);

        return entries.Cast<StockSectionEntry>().ToList();
    }
}
