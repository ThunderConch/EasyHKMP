namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// The silhouettes from HybridCoop/Art/Skins, drawn in head coordinates so the mask
/// follows the knight's individual animation frames, facing and head tilt.
/// </summary>
internal static class AbyssMaskDesigns {
    private static readonly Paint Ivory = new(242, 234, 219);
    private static readonly Paint Stone = new(159, 153, 153);
    private static readonly Paint Crack = new(87, 79, 79);

    public static readonly (string Name, SkinDesign Design)[] All = [
        ("Three Prongs", Create(ThreeProngs, new Paint(73, 67, 91))),
        ("Broken Tine", Create(BrokenTine, new Paint(75, 74, 92))),
        ("Wide Horns", Create(WideHorns, new Paint(58, 77, 87)))
    ];

    private static SkinDesign Create(System.Action<HeadCanvas> draw, Paint cloak) => new() {
        HeadTop = Ivory,
        HeadBottom = new Paint(209, 201, 192),
        EyeEdge = new Paint(12, 10, 15),
        EyeMiddle = new Paint(12, 10, 15),
        Lid = 0.16f,
        LidSlope = 0.32f,
        Cloak = (_, _) => cloak,
        Draw = draw
    };

    private static void ThreeProngs(HeadCanvas canvas) {
        for (int side = -1; side <= 1; side += 2) {
            canvas.Behind(Stone, Ivory,
                side * 0.38f, 0.66f, 0f, side * 1.05f, 0.49f, 20f,
                side * 1.22f, 1.09f, 0f, side * 1.19f, 1.61f, 0f,
                side * 0.78f, 1.95f, 20f, side * 0.89f, 1.45f, 0f,
                side * 0.81f, 1.08f, 0f);
        }
        canvas.Behind(Stone, Ivory, -0.31f, 0.72f, 0.24f, -0.2f, 1.39f, 20.24f,
            0.18f, 1.39f, 20.24f, 0.24f, 0.77f, 0.24f);
        canvas.Face(Crack, 0.42f, -0.63f, 20.85f, 0.83f, -0.47f, 20.64f, 0.57f, -0.62f, 20.79f);
    }

    private static void BrokenTine(HeadCanvas canvas) {
        canvas.Behind(Stone, Ivory, 0.30f, 0.55f, 0f, 1.03f, 0.34f, 20f,
            1.27f, 1.42f, 0f, 1.23f, 1.96f, 0f, 0.74f, 2.23f, 20f,
            0.9f, 1.79f, 0f, 0.75f, 1.22f, 0f);
        canvas.Behind(Stone, Ivory, -0.99f, 0.41f, 0f, -1.0f, 1.18f, 20f,
            -0.66f, 1.3f, 20f, -0.55f, 1.10f, 20f, -0.34f, 0.66f, 0f);
        canvas.Face(Crack, -0.71f, 0.74f, 20.57f, -0.49f, 0.56f, 20.77f,
            -0.58f, 0.38f, 20.8f, -0.82f, 0.24f, 20.62f, -0.63f, 0.44f, 20.78f,
            -0.57f, 0.55f, 20.77f);
    }

    private static void WideHorns(HeadCanvas canvas) {
        for (int side = -1; side <= 1; side += 2) {
            canvas.Behind(Stone, Ivory, side * 0.42f, 0.69f, 0f, side * 0.88f, 0.94f, 0f,
                side * 1.57f, 0.65f, 0f, side * 2.0f, 0.61f, 20f,
                side * 2.08f, 0.37f, 20f, side * 1.61f, 0.49f, 0f, side * 0.92f, 0.30f, 0f);
            canvas.Face(Stone, side * 0.49f, 0.78f, 20.64f, side * 0.73f, 0.42f, 20.68f,
                side * 0.8f, 0.18f, 20.60f, side * 0.67f, 0.42f, 20.71f);
        }
    }
}
