// Reference objects (props) and the floor grid: plain colour, no textures.
// Lighting comes from the face normal (screen-space derivatives), lit from both sides.

cbuffer cb_camera : register(b0)
{
	float4x4 wvp;
}

cbuffer cb_prop : register(b3)
{
	float4x4 world;
	float4 color;    // rgb, a = opacity
	float4 options;  // x: 1 = shaded faces, 0 = flat colour (lines)
}

struct VS_IN
{
	float3 position : POSITION;
};

struct PS_IN
{
	float4 position : SV_Position;
	float3 wpos : TEXCOORD0;
};

PS_IN VS(VS_IN input)
{
	PS_IN output;
	float4 p = mul(world, float4(input.position, 1));
	output.position = mul(wvp, p);
	output.wpos = p.xyz;
	return output;
}

float4 PS(PS_IN input) : SV_Target
{
	if (options.x < 0.5)
		return color;
	float3 n = normalize(cross(ddx(input.wpos), ddy(input.wpos)));
	float3 light = normalize(float3(0.35, -0.55, 0.75));
	float shade = 0.42 + 0.58 * abs(dot(n, light));
	return float4(color.rgb * shade, color.a);
}
