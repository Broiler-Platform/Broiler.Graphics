using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

internal static partial class GlslBuiltIns
{
    private const float RadiansPerDegree = (float)(Math.PI / 180);
    private const float DegreesPerRadian = (float)(180 / Math.PI);

    // The fields of this class that are set at the start stand in the other file and call these. So there can be none here.
    private static FrozenDictionary<GlslSignature, GlslBuiltInFunction> BuildEs100()
    {
        var functions = new Dictionary<GlslSignature, GlslBuiltInFunction>();
        AddNumberFunctionsOfBoth(functions);
        AddVectorFunctionsOfBoth(functions);
        AddTextureFunctionsOfEs100(functions);
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);
            foreach (string name in (string[])["dFdx", "dFdy", "fwidth"])
                functions.Add(new GlslSignature(name, [type]), new GlslBuiltInFunction(type, GlslStage.Fragment, GlslExtensions.StandardDerivatives, null));
        }

        return functions.ToFrozenDictionary();
    }

    private static FrozenDictionary<GlslSignature, GlslBuiltInFunction> BuildEs300()
    {
        var functions = new Dictionary<GlslSignature, GlslBuiltInFunction>();
        AddNumberFunctionsOfBoth(functions);
        AddVectorFunctionsOfBoth(functions);
        AddNumberFunctionsOfEs300(functions);
        AddVectorFunctionsOfEs300(functions);
        AddTextureFunctionsOfEs300(functions);
        return functions.ToFrozenDictionary();
    }

    /// <summary>
    /// Functions of both versions that treat each component by itself (8.1 to 8.3). Where the specification calls a
    /// result undefined, browsers fold it to zero.
    /// </summary>
    private static void AddNumberFunctionsOfBoth(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);

            One("radians", x => x * RadiansPerDegree);
            One("degrees", x => x * DegreesPerRadian);
            One("sin", MathF.Sin);
            One("cos", MathF.Cos);
            One("tan", MathF.Tan);
            One("asin", x => MathF.Abs(x) > 1 ? 0 : MathF.Asin(x));
            One("acos", x => MathF.Abs(x) > 1 ? 0 : MathF.Acos(x));
            One("atan", MathF.Atan);
            Two("atan", (y, x) => y == 0 && x == 0 ? 0 : MathF.Atan2(y, x));

            Two("pow", (x, y) => x < 0 || (x == 0 && y <= 0) ? 0 : MathF.Pow(x, y));
            One("exp", MathF.Exp);
            One("log", x => x <= 0 ? 0 : MathF.Log(x));
            One("exp2", x => MathF.Pow(2, x));
            One("log2", x => x <= 0 ? 0 : MathF.Log2(x));
            One("sqrt", x => x < 0 ? 0 : MathF.Sqrt(x));
            One("inversesqrt", x => x <= 0 ? 0 : 1 / MathF.Sqrt(x));

            One("abs", MathF.Abs);
            One("sign", x => x > 0 ? 1 : x < 0 ? -1 : 0);
            One("floor", MathF.Floor);
            One("ceil", MathF.Ceiling);
            One("fract", x => x - MathF.Floor(x));
            Two("mod", (x, y) => x - (y * MathF.Floor(x / y)));
            Two("min", (x, y) => y < x ? y : x);
            Two("max", (x, y) => x < y ? y : x);
            Two("step", (edge, x) => x < edge ? 0 : 1);
            Three("clamp", type, type, type, Clamp);
            Three("mix", type, type, type, Mix);
            Three("smoothstep", type, type, type, SmoothStep);

            // Some of them also take one number that goes with every component.
            if (size > 1)
            {
                GlslType one = GlslType.Float;
                TwoOf("mod", type, one, (x, y) => x - (y * MathF.Floor(x / y)));
                TwoOf("min", type, one, (x, y) => y < x ? y : x);
                TwoOf("max", type, one, (x, y) => x < y ? y : x);
                TwoOf("step", one, type, (edge, x) => x < edge ? 0 : 1);
                Three("clamp", type, one, one, Clamp);
                Three("mix", type, type, one, Mix);
                Three("smoothstep", one, one, type, SmoothStep);
            }

            void One(string name, Func<float, float> calculate) => Add(name, [type], (x, _, _) => calculate(x));
            void Two(string name, Func<float, float, float> calculate) => TwoOf(name, type, type, calculate);
            void TwoOf(string name, GlslType first, GlslType second, Func<float, float, float> calculate) => Add(name, [first, second], (x, y, _) => calculate(x, y));
            void Three(string name, GlslType first, GlslType second, GlslType third, Func<float, float, float, float> calculate) => Add(name, [first, second, third], calculate);
            void Add(string name, GlslType[] parameters, Func<float, float, float, float> calculate) =>
                functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(type, null, GlslExtensions.None, arguments => ForEachComponent(type, arguments, calculate)));
        }
    }

    private static float Clamp(float x, float low, float high) => low > high ? 0 : MathF.Min(MathF.Max(x, low), high);

    private static float Mix(float x, float y, float a) => (x * (1 - a)) + (y * a);

    private static float SmoothStep(float low, float high, float x)
    {
        if (low >= high)
            return 0;
        float t = Clamp((x - low) / (high - low), 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>Functions of both versions that look at all components together (8.4 to 8.6, and in GLSL ES 3.00 8.5 to 8.7).</summary>
    private static void AddVectorFunctionsOfBoth(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);
            Add("length", GlslType.Float, [type], a => GlslConstant.From(Length(a[0])));
            Add("distance", GlslType.Float, [type, type], a => GlslConstant.From(Length(GlslArithmetic.Apply(GlslTokenKind.Minus, type, a[0], a[1]))));
            Add("dot", GlslType.Float, [type, type], a => GlslConstant.From(Dot(a[0], a[1])));
            Add("normalize", type, [type], a =>
            {
                float length = Length(a[0]);
                return Make(type, i => length > 0 ? a[0].Float(i) / length : 0);
            });
            Add("faceforward", type, [type, type, type], a =>
            {
                float side = Dot(a[2], a[1]) < 0 ? 1 : -1;
                return Make(type, i => side * a[0].Float(i));
            });
            Add("reflect", type, [type, type], a =>
            {
                float twice = 2 * Dot(a[1], a[0]);
                return Make(type, i => a[0].Float(i) - (twice * a[1].Float(i)));
            });
            Add("refract", type, [type, type, GlslType.Float], a =>
            {
                float eta = a[2].Float(0);
                float dot = Dot(a[1], a[0]);
                float k = 1 - (eta * eta * (1 - (dot * dot)));
                return Make(type, i => k < 0 ? 0 : (eta * a[0].Float(i)) - (((eta * dot) + MathF.Sqrt(k)) * a[1].Float(i)));
            });
        }

        Add("cross", Vec3, [Vec3, Vec3], a => Make(Vec3, i =>
        {
            int next = (i + 1) % 3;
            int last = (i + 2) % 3;
            return (a[0].Float(next) * a[1].Float(last)) - (a[1].Float(next) * a[0].Float(last));
        }));

        for (int size = 2; size <= 4; size++)
        {
            GlslType matrix = GlslType.Matrix(size, size);
            Add("matrixCompMult", matrix, [matrix, matrix], a => Make(matrix, i => a[0].Float(i) * a[1].Float(i)));

            GlslType truth = GlslType.Vector(GlslBasicType.Bool, size);
            AddComparisons(functions, GlslType.Vector(GlslBasicType.Float, size));
            AddComparisons(functions, GlslType.Vector(GlslBasicType.Int, size));
            AddComparisons(functions, truth);
            Add("any", GlslType.Bool, [truth], a => GlslConstant.From(a[0].Bits.Contains(1)));
            Add("all", GlslType.Bool, [truth], a => GlslConstant.From(!a[0].Bits.Contains(0)));
            Add("not", truth, [truth], a => GlslArithmetic.Apply(GlslTokenKind.Not, a[0]));
        }

        void Add(string name, GlslType result, GlslType[] parameters, Func<GlslConstant[], GlslConstant> evaluate) =>
            functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(result, null, GlslExtensions.None, evaluate));
    }

    /// <summary>Functions that compare two vectors component by component. Truth values can only be equal or not.</summary>
    private static void AddComparisons(Dictionary<GlslSignature, GlslBuiltInFunction> functions, GlslType type)
    {
        GlslType truth = GlslType.Vector(GlslBasicType.Bool, type.Rows);
        if (type.Basic != GlslBasicType.Bool)
        {
            Add("lessThan", (a, b, i) => GlslArithmetic.IsLess(a, b, i));
            Add("lessThanEqual", (a, b, i) => !GlslArithmetic.IsLess(b, a, i));
            Add("greaterThan", (a, b, i) => GlslArithmetic.IsLess(b, a, i));
            Add("greaterThanEqual", (a, b, i) => !GlslArithmetic.IsLess(a, b, i));
        }

        Add("equal", (a, b, i) => GlslArithmetic.IsEqual(a, b, i, type.Basic));
        Add("notEqual", (a, b, i) => !GlslArithmetic.IsEqual(a, b, i, type.Basic));

        void Add(string name, Func<GlslConstant, GlslConstant, int, bool> holds) => functions.Add(
            new GlslSignature(name, [type, type]),
            new GlslBuiltInFunction(truth, null, GlslExtensions.None, a => MakeBits(truth, i => holds(a[0], a[1], i) ? 1 : 0)));
    }

    // ---- GLSL ES 3.00 ------------------------------------------------------------------------------

    /// <summary>What GLSL ES 3.00 has on top of both, for each component by itself (8.1 to 8.3, and 8.9).</summary>
    private static void AddNumberFunctionsOfEs300(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);
            GlslType whole = GlslType.Vector(GlslBasicType.Int, size);
            GlslType natural = GlslType.Vector(GlslBasicType.UInt, size);
            GlslType truth = GlslType.Vector(GlslBasicType.Bool, size);

            One("sinh", MathF.Sinh);
            One("cosh", MathF.Cosh);
            One("tanh", MathF.Tanh);
            One("asinh", MathF.Asinh);
            One("acosh", x => x < 1 ? 0 : MathF.Acosh(x));
            One("atanh", x => MathF.Abs(x) >= 1 ? 0 : MathF.Atanh(x));
            One("trunc", MathF.Truncate);
            One("round", x => MathF.Round(x, MidpointRounding.AwayFromZero));
            One("roundEven", x => MathF.Round(x, MidpointRounding.ToEven));
            functions.Add(new GlslSignature("modf", [type, type]), new GlslBuiltInFunction(type, null, GlslExtensions.None, null) { OutputArgument = 1 });
            Add("mix", type, [type, type, truth], a => MakeBits(type, i => a[a[2].Bool(i) ? 1 : 0].Int(i)));
            Add("isnan", truth, [type], a => MakeBits(truth, i => float.IsNaN(a[0].Float(i)) ? 1 : 0));
            Add("isinf", truth, [type], a => MakeBits(truth, i => float.IsInfinity(a[0].Float(i)) ? 1 : 0));
            Add("floatBitsToInt", whole, [type], a => new GlslConstant(whole, a[0].Bits.ToArray()));
            Add("floatBitsToUint", natural, [type], a => new GlslConstant(natural, a[0].Bits.ToArray()));
            Add("intBitsToFloat", type, [whole], a => new GlslConstant(type, a[0].Bits.ToArray()));
            Add("uintBitsToFloat", type, [natural], a => new GlslConstant(type, a[0].Bits.ToArray()));

            Add("abs", whole, [whole], a => MakeBits(whole, i => a[0].Int(i) < 0 ? unchecked(-a[0].Int(i)) : a[0].Int(i)));
            Add("sign", whole, [whole], a => MakeBits(whole, i => Math.Sign(a[0].Int(i))));
            foreach (GlslType of in (GlslType[])[whole, natural])
            {
                foreach (GlslType other in (GlslType[])(size == 1 ? [of] : [of, new GlslType(of.Basic)]))
                {
                    Add("min", of, [of, other], a => MakeBits(of, i => Least(a[0], a[1], i)));
                    Add("max", of, [of, other], a => MakeBits(of, i => Greatest(a[0], a[1], i)));

                    Add("clamp", of, [of, other, other], a => MakeBits(of, i => Clamp(a, i)));
                }
            }

            // Nothing changes from one pixel to the next if the value is constant (4.3.3).
            foreach (string name in (string[])["dFdx", "dFdy", "fwidth"])
                functions.Add(new GlslSignature(name, [type]), new GlslBuiltInFunction(type, GlslStage.Fragment, GlslExtensions.None, _ => Make(type, _ => 0)));

            void One(string name, Func<float, float> calculate) => Add(name, type, [type], a => ForEachComponent(type, a, (x, _, _) => calculate(x)));
            void Add(string name, GlslType result, GlslType[] parameters, Func<GlslConstant[], GlslConstant> evaluate) =>
                functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(result, null, GlslExtensions.None, evaluate));
        }
    }

    /// <summary>The same as for floating point numbers, and limits in the wrong order give zero there, too.</summary>
    private static int Clamp(GlslConstant[] arguments, int index)
    {
        (GlslConstant number, GlslConstant low, GlslConstant high) = (arguments[0], arguments[1], arguments[2]);
        int limit = low.Count == 1 ? 0 : index;
        if (GlslArithmetic.IsLess(high, low, limit))
            return 0;
        int lifted = Greatest(number, low, index);
        return number.Type.Basic == GlslBasicType.UInt
            ? unchecked((int)Math.Min((uint)lifted, high.UInt(limit)))
            : Math.Min(lifted, high.Int(limit));
    }

    private static int Least(GlslConstant left, GlslConstant right, int index)
    {
        int other = right.Count == 1 ? 0 : index;
        return left.Type.Basic == GlslBasicType.UInt
            ? unchecked((int)Math.Min(left.UInt(index), right.UInt(other)))
            : Math.Min(left.Int(index), right.Int(other));
    }

    private static int Greatest(GlslConstant left, GlslConstant right, int index)
    {
        int other = right.Count == 1 ? 0 : index;
        return left.Type.Basic == GlslBasicType.UInt
            ? unchecked((int)Math.Max(left.UInt(index), right.UInt(other)))
            : Math.Max(left.Int(index), right.Int(other));
    }

    /// <summary>What it has on top of both for packing, matrices and comparing (8.4, 8.6 and 8.7).</summary>
    private static void AddVectorFunctionsOfEs300(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int columns = 2; columns <= 4; columns++)
        {
            AddComparisons(functions, GlslType.Vector(GlslBasicType.UInt, columns));
            for (int rows = 2; rows <= 4; rows++)
            {
                GlslType matrix = GlslType.Matrix(columns, rows);
                GlslType turned = GlslType.Matrix(rows, columns);
                int height = rows;
                Add("transpose", turned, [matrix], a => Make(turned, i => a[0].Float((i % turned.Rows * height) + (i / turned.Rows))));
                Add("outerProduct", matrix, [GlslType.Vector(GlslBasicType.Float, rows), GlslType.Vector(GlslBasicType.Float, columns)],
                    a => Make(matrix, i => a[0].Float(i % height) * a[1].Float(i / height)));
                if (rows != columns)
                    Add("matrixCompMult", matrix, [matrix, matrix], a => Make(matrix, i => a[0].Float(i) * a[1].Float(i)));
            }

            GlslType square = GlslType.Matrix(columns, columns);
            Add("determinant", GlslType.Float, [square], a => GlslConstant.From(GlslArithmetic.Determinant(a[0])));
            Add("inverse", square, [square], a => GlslArithmetic.Inverse(a[0]));
        }

        GlslType number = GlslType.UInt;
        Add("packSnorm2x16", number, [Vec2], a => Packed(a[0], x => (int)MathF.Round(Clamp(x, -1, 1) * 32767)));
        Add("packUnorm2x16", number, [Vec2], a => Packed(a[0], x => (int)MathF.Round(Clamp(x, 0, 1) * 65535)));
        Add("packHalf2x16", number, [Vec2], a => Packed(a[0], x => BitConverter.HalfToInt16Bits((Half)x)));
        Add("unpackSnorm2x16", Vec2, [number], a => Make(Vec2, i => Clamp((short)Part(a[0], i) / 32767f, -1, 1)));
        Add("unpackUnorm2x16", Vec2, [number], a => Make(Vec2, i => Part(a[0], i) / 65535f));
        Add("unpackHalf2x16", Vec2, [number], a => Make(Vec2, i => (float)BitConverter.UInt16BitsToHalf(Part(a[0], i))));

        static GlslConstant Packed(GlslConstant vector, Func<float, int> convert) =>
            GlslConstant.From((uint)(ushort)convert(vector.Float(0)) | ((uint)(ushort)convert(vector.Float(1)) << 16));
        static ushort Part(GlslConstant packed, int index) => (ushort)(packed.UInt(0) >> (16 * index));
        void Add(string name, GlslType result, GlslType[] parameters, Func<GlslConstant[], GlslConstant> evaluate) =>
            functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(result, null, GlslExtensions.None, evaluate));
    }

    // ---- calculating -------------------------------------------------------------------------------

    private static GlslConstant ForEachComponent(GlslType type, GlslConstant[] arguments, Func<float, float, float, float> calculate)
    {
        return Make(type, i => calculate(Component(0, i), Component(1, i), Component(2, i)));

        float Component(int argument, int i) =>
            argument >= arguments.Length ? 0 : arguments[argument].Float(arguments[argument].Count == 1 ? 0 : i);
    }

    private static GlslConstant Make(GlslType type, Func<int, float> component) => MakeBits(type, i => GlslArithmetic.BitsOf(component(i)));

    private static GlslConstant MakeBits(GlslType type, Func<int, int> component)
    {
        var bits = new int[(int)type.Size];
        for (int i = 0; i < bits.Length; i++)
            bits[i] = component(i);
        return new GlslConstant(type, bits);
    }

    private static float Dot(GlslConstant left, GlslConstant right)
    {
        float sum = 0;
        for (int i = 0; i < left.Count; i++)
            sum += left.Float(i) * right.Float(i);
        return sum;
    }

    private static float Length(GlslConstant vector) => MathF.Sqrt(Dot(vector, vector));
}
