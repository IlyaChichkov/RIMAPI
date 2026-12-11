using System;
using System.Globalization;
using Newtonsoft.Json;

namespace RIMAPI.Models
{
    public sealed class GameStepRequestDto
    {
        [JsonConverter(typeof(TickCountConverter))]
        public int? Ticks { get; set; }
    }

    public sealed class GameStepResultDto
    {
        public int StartTick { get; set; }
        public int EndTick { get; set; }
        public int TicksAdvanced { get; set; }
        public bool IsPaused { get; set; }
    }

    // Counts must not be rounded from JSON decimals or coerced from strings/bools.
    public sealed class TickCountConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => objectType == typeof(int?);

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue,
            JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            if (reader.TokenType != JsonToken.Integer || !int.TryParse(
                Convert.ToString(reader.Value, CultureInfo.InvariantCulture), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int ticks))
                throw new JsonSerializationException("ticks must be a 32-bit JSON integer.");
            return ticks;
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
            writer.WriteValue(value);
    }
}
