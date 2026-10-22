#include "XamlBlurBrush.h"
#include "effects/CompositeEffect.h"
#include "effects/FloodEffect.h"
#include "effects/GaussianBlurEffect.h"
#include <winrt/Windows.Foundation.Collections.h>

XamlBlurBrush::XamlBlurBrush(wuc::Compositor compositor, float blurAmount, wfn::float4 tint) :
	m_compositor(std::move(compositor)),
	m_blurAmount(blurAmount),
	m_tint(tint)
{ }

void XamlBlurBrush::OnConnected()
{
	if (!CompositionBrush())
	{
		auto backdropBrush = m_compositor.CreateBackdropBrush();

		auto blurEffect = winrt::make_self<GaussianBlurEffect>();
		blurEffect->Source = wuc::CompositionEffectSourceParameter(L"backdrop");
		blurEffect->BlurAmount = m_blurAmount;

		auto floodEffect = winrt::make_self<FloodEffect>();
		floodEffect->Color = m_tint;

		auto compositeEffect = winrt::make_self<CompositeEffect>();
		compositeEffect->Sources.push_back(*blurEffect);
		compositeEffect->Sources.push_back(*floodEffect);
		compositeEffect->Mode = D2D1_COMPOSITE_MODE_SOURCE_OVER;

		// Fade the blur in from the top edge so there is no hard line against the content behind the taskbar:
		// fully transparent at the top, fully blurred at the bottom, eased in between. Done inside the effect
		// graph (destination-in keeps the blur only where the gradient is opaque), because a backdrop blur
		// wrapped in a CompositionMaskBrush renders nothing.
		auto fadeEffect = winrt::make_self<CompositeEffect>();
		fadeEffect->Name(L"FadeEffect");   // effect names must be unique within one graph
		fadeEffect->Sources.push_back(*compositeEffect);
		fadeEffect->Sources.push_back(wuc::CompositionEffectSourceParameter(L"fade"));
		fadeEffect->Mode = D2D1_COMPOSITE_MODE_DESTINATION_IN;

		auto fade = m_compositor.CreateLinearGradientBrush();
		fade.StartPoint({ 0.0f, 0.0f });
		fade.EndPoint({ 0.0f, 1.0f });
		constexpr float stops[][2] = { { 0.0f, 0.0f }, { 0.25f, 0.18f }, { 0.5f, 0.5f }, { 0.75f, 0.82f }, { 1.0f, 1.0f } };
		for (const auto &[offset, alpha] : stops)
		{
			fade.ColorStops().Append(m_compositor.CreateColorGradientStop(offset, { static_cast<uint8_t>(alpha * 255.0f), 255, 255, 255 }));
		}

		try
		{
			auto factory = m_compositor.CreateEffectFactory(*fadeEffect);
			auto blurBrush = factory.CreateBrush();
			blurBrush.SetSourceParameter(L"backdrop", backdropBrush);
			blurBrush.SetSourceParameter(L"fade", fade);
			CompositionBrush(blurBrush);
		}
		catch (const winrt::hresult_error &)
		{
			// Fall back to the plain blur so the taskbar never ends up with no effect at all.
			auto factory = m_compositor.CreateEffectFactory(*compositeEffect);
			auto blurBrush = factory.CreateBrush();
			blurBrush.SetSourceParameter(L"backdrop", backdropBrush);
			CompositionBrush(blurBrush);
		}
	}
}

void XamlBlurBrush::OnDisconnected()
{
	if (const auto brush = CompositionBrush())
	{
		brush.Close();
		CompositionBrush(nullptr);
	}
}
