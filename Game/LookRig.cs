using Godot;
using Sim;

/// <summary>
/// Puts a <see cref="Look"/> on screen: one node that holds the environment, the sun and the
/// weather. <c>LookRig.AddTo(scene, Look.Winter)</c> is all a scene needs, and setting
/// <see cref="Look"/> later swaps it. The scene should have no other WorldEnvironment or sun.
/// </summary>
public partial class LookRig : Node3D
{
    private const string BackgroundShader = """
        shader_type sky;
        uniform vec3 top : source_color;
        uniform vec3 bottom : source_color;
        uniform vec3 above : source_color;
        uniform vec3 below : source_color;
        uniform vec3 shine : source_color;
        uniform vec3 room : source_color;
        uniform float shining = 0.0;

        // Eight tall windows with bars all around, and a ring of lamps above them.
        vec3 mirrored(vec3 eye) {
            float turn = atan(eye.z, eye.x) * 8.0 / 6.2831853, side = abs(fract(turn) - 0.5);
            float window = (1.0 - smoothstep(0.13, 0.17, side)) * smoothstep(0.02, 0.06, eye.y) * (1.0 - smoothstep(0.42, 0.50, eye.y));
            float lamp = (1.0 - smoothstep(0.02, 0.10, abs(eye.y - 0.80))) * (1.0 - smoothstep(0.25, 0.35, side));
            return mix(room * 0.25, room, smoothstep(-0.4, 0.5, eye.y)) + shine * shining * (window + 1.4 * lamp);
        }

        void sky() {
            // The cubemap pass feeds the ambient light, the other one fills the screen.
            if (AT_CUBEMAP_PASS) COLOR = mix(below, above, smoothstep(-0.7, 0.7, EYEDIR.y)) + (shining > 0.0 ? mirrored(EYEDIR) : vec3(0.0));
            else COLOR = mix(top, bottom, smoothstep(0.0, 1.0, SCREEN_UV.y));
        }
        """;

    private readonly Godot.Environment _environment = new();
    private readonly ShaderMaterial _background = new();
    private readonly DirectionalLight3D _sun = new() { Name = "Sun" };
    private WeatherView? _weather;
    private WeatherLook? _falling;
    private Look _look = Look.Neutral;
    private WallCut _indoors = WallCut.None;

    public static LookRig AddTo(Node scene, Look look)
    {
        var rig = new LookRig { Name = "Look", Look = look };
        scene.AddChild(rig);
        return rig;
    }

    public LookRig()
    {
        _background.Shader = new Shader { Code = BackgroundShader };
        _environment.BackgroundMode = Godot.Environment.BGMode.Sky;
        _environment.Sky = new Sky { SkyMaterial = _background, RadianceSize = Sky.RadianceSizeEnum.Size32 };
        _environment.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
        _environment.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        AddChild(new WorldEnvironment { Environment = _environment });
        AddChild(_sun);
        Show(_look);
    }

    public Look Look
    {
        get => _look;
        set
        {
            if (value == _look) return;
            _look = value;
            Show(value);
        }
    }

    /// <summary>
    /// The building that is shown without its roof and upper walls, or <see cref="WallCut.None"/>.
    /// Weather that stays outdoors is not drawn over it. Pass on what WorldView got.
    /// </summary>
    public WallCut Indoors
    {
        get => _indoors;
        set
        {
            if (value == _indoors) return;
            _indoors = value;
            _weather?.SetIndoors(value);
        }
    }

    private void Show(Look look)
    {
        _background.SetShaderParameter("top", look.BackgroundTop);
        _background.SetShaderParameter("bottom", look.BackgroundBottom);
        // For things that fade into the background, such as the end of a street.
        RenderingServer.GlobalShaderParameterSet("background_top", look.BackgroundTop);
        RenderingServer.GlobalShaderParameterSet("background_bottom", look.BackgroundBottom);
        _background.SetShaderParameter("above", look.AmbientAbove);
        _background.SetShaderParameter("below", look.AmbientBelow);

        var env = _environment;
        _background.SetShaderParameter("shining", look.Shine?.Strength ?? 0);
        if (look.Shine is { } shine)
        {
            _background.SetShaderParameter("shine", shine.Color);
            _background.SetShaderParameter("room", shine.Room);
        }
        var size = look.Shine != null ? Sky.RadianceSizeEnum.Size128 : Sky.RadianceSizeEnum.Size32;
        if (env.Sky.RadianceSize != size) env.Sky.RadianceSize = size;
        env.ReflectedLightSource = look.Shine != null ? Godot.Environment.ReflectionSource.Sky : Godot.Environment.ReflectionSource.Disabled;
        env.GlowEnabled = look.Glow != null;
        if (look.Glow is { } glow)
        {
            env.GlowIntensity = glow.Strength;
            env.GlowStrength = 1f;
            env.GlowBloom = 0f;
            env.GlowHdrThreshold = glow.From;
            env.GlowHdrScale = 2f;
            env.GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Additive;
            for (int level = 0; level < 7; level++)
                env.SetGlowLevel(level, level switch { 1 => 1f - 0.5f * glow.Wide, 2 => 1f, 3 => 0.4f + 0.6f * glow.Wide, 4 => glow.Wide, 5 => 0.7f * glow.Wide, _ => 0 });
        }
        env.AmbientLightEnergy = look.AmbientEnergy;
        env.TonemapMode = look.ToneMapper;
        env.TonemapExposure = look.Exposure;
        env.TonemapWhite = look.White;
        env.AdjustmentEnabled = true;
        env.AdjustmentBrightness = look.Brightness;
        env.AdjustmentContrast = look.Contrast;
        env.AdjustmentSaturation = look.Saturation;

        env.FogEnabled = look.Fog != null;
        if (look.Fog is { } fog)
        {
            env.FogMode = Godot.Environment.FogModeEnum.Depth;
            env.FogLightColor = fog.Color;
            env.FogDensity = fog.Strength;
            env.FogDepthBegin = IsoCamera.Distance + fog.Near;
            env.FogDepthEnd = IsoCamera.Distance + fog.Far;
            env.FogDepthCurve = 1f;
            env.FogSunScatter = 0f;
            env.FogSkyAffect = 0f; // the background has its own colours
        }

        env.SsaoEnabled = look.Occlusion != null;
        if (look.Occlusion is { } occlusion)
        {
            env.SsaoRadius = occlusion.Radius;
            env.SsaoIntensity = occlusion.Intensity;
            env.SsaoPower = occlusion.Power;
            env.SsaoLightAffect = occlusion.InSunlight;
        }

        SetUpSun(_sun, look.Sun);

        if (_weather != null && look.Weather == _falling) return; // a look that only changes by degrees must not start the weather anew
        _falling = look.Weather;
        _weather?.QueueFree();
        _weather = null;
        if (look.Weather is { } weather)
        {
            _weather = new WeatherView(weather);
            _weather.SetIndoors(_indoors);
            AddChild(_weather);
        }
    }

    /// <summary>
    /// The camera keeps its near and far plane tight around the scene (see <see cref="IsoCamera"/>),
    /// and Godot fits the shadow map of an orthographic view to exactly that range. One map
    /// for the whole view is then sharper than several, and has no seams.
    /// </summary>
    public static void SetUpSun(DirectionalLight3D light, SunLook sun)
    {
        light.RotationDegrees = new Vector3(-sun.Elevation, sun.Heading, 0);
        light.LightColor = sun.Color;
        light.LightEnergy = sun.Energy;
        light.ShadowEnabled = sun.Shadows;
        light.ShadowOpacity = sun.ShadowOpacity;
        light.ShadowBlur = sun.ShadowBlur;
        light.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal;
        // Beyond anything the camera shows, and without the usual fading out in the distance.
        light.DirectionalShadowMaxDistance = IsoCamera.Distance * 4;
        light.DirectionalShadowFadeStart = 1f;
        // How far outside the view, towards the sun, large objects still cast undistorted shadows.
        light.DirectionalShadowPancakeSize = 30f;
        // Relative to the depth of the shadow map, so the default would lift shadows several
        // centimetres off things and swallow those of low walls and steps.
        light.ShadowBias = 0.03f;
    }
}
