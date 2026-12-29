#pragma once
#include <cassert>
#include <cstdio>
#include <initializer_list>
#include "../src/spaced_2x.h"

// Shared by the full camera suite and the standalone CPU tracker runner.
static void test_spaced_2x_tracker()
{
	using namespace spaced_2x;
	const auto at = [](unsigned delivery, unsigned period, unsigned i, unsigned j, unsigned n) -> uint64_t {
		if (delivery < 2)
			return 1000ull + uint64_t(n) * (period / 2) + (delivery ? (n % 3) * (period / 80) : 0);
		const unsigned repeat = period == 12600 ? 500 : 1400;
		return 1000ull + uint64_t(i) * period + j * repeat +
			(delivery == 3 ? (i % 5) * 80 + (j % 3) * 30 : 0);
	};

	// Uniform, uniform jitter, captured burst cadence, and burst jitter.
	// The longer periods used to miss the old 3--30 ms gap seed entirely.
	for (unsigned delivery = 0; delivery < 4; ++delivery)
	for (unsigned period : {12600u, 18500u, 34700u, 48000u})
	for (uint32_t first : {0u, 0xfffffff0u})
	{
		Tracker normal;
		for (unsigned n = 0; n < 80; ++n)
		{
			const Picture p = normal.observe(first + n / 2, at(delivery, period, n / 2, n % 2, n));
			assert(p.active && p.marker == first + n / 2);
			if (n >= 4) assert(p.step == int(n % 2) && p.fallback == p.step);
		}

		// Assert source-picture ordinal, including the third/singleton group
		// and the return shift; checking active mode alone misses this bug.
		for (int separation = 1; separation <= 6; ++separation)
		for (int shift : {-1, 1})
		{
			Tracker t;
			unsigned n = 0;
			for (int i = 0; i < 36; ++i)
			{
				const int count = 2 + (i == 12 ? shift : i == 12 + separation ? -shift : 0);
				for (int j = 0; j < count; ++j, ++n)
				{
					const Picture p = t.observe(first + i, at(delivery, period, i, j, n));
					assert(p.active && p.marker == first + i);
					if (n >= 16) assert(p.step != unknown && 2 * i + p.step == int(n));
				}
			}
		}

		// A persistent offset can be a genuine omitted picture with no
		// observable timing break (especially burst delivery). There is no
		// oracle for that distinction: document both recovery bounds.
		for (int shift : {-1, 1})
		{
			Tracker t;
			unsigned n = 0;
			for (unsigned i = 0; i < 30; ++i)
			for (unsigned j = 0, count = i == 12 ? unsigned(2 + shift) : 2; j < count; ++j, ++n)
			{
				const Picture p = t.observe(first + i, at(delivery, period, i, j, n));
				if (i == 14) assert(p.step == int(j) + shift && p.fallback == p.step);
				if (i >= 15) assert(p.fallback == int(j));
				if (i >= 19) assert(p.step == int(j));
			}
		}
	}

	// Actual uniform-delivery drops retain the physical timestamps; the
	// missing callback is a doubled gap, rather than a renumbered ordinal.
	for (uint32_t first : {0u, 0xfffffff4u})
	for (unsigned missing : {24u, 25u})
	for (unsigned count : {1u, 2u})
	{
		Tracker t;
		for (unsigned n = 0; n < 80; ++n)
		{
			if (n >= missing && n < missing + count) continue;
			const Picture p = t.observe(first + n / 2, 1000ull + n * 17350ull);
			if (n == missing + count) assert(p.active && p.step == unknown && p.fallback == unknown);
			if (n >= missing + count + 6) assert(p.step == int(n % 2));
		}
	}

	// In burst delivery a missing whole pair advances the marker by two.
	for (unsigned delivery : {2u, 3u})
	{
		Tracker t;
		for (unsigned n = 0; n < 80; ++n)
		{
			if (n == 24 || n == 25) continue;
			const Picture p = t.observe(0xfffffff4u + n / 2, at(delivery, 34700, n / 2, n % 2, n));
			if (n == 26) assert(p.step == unknown && p.fallback == unknown);
			if (n >= 32) assert(p.step == int(n % 2));
		}
	}
	// A single missing burst picture may not leave a distinguishable gap.
	// Use physical timestamps/roles here (not callback ordinals), and make
	// the early fallback and the longer primary recovery explicit.
	for (unsigned delivery : {2u, 3u})
	for (unsigned missing : {24u, 25u})
	{
		Tracker t;
		for (unsigned n = 0; n < 80; ++n)
		{
			if (n == missing) continue;
			const Picture p = t.observe(0xfffffff4u + n / 2, at(delivery, 34700, n / 2, n % 2, n));
			if (n >= 30) assert(p.fallback == int(n % 2));
			if (n >= 38) assert(p.step == int(n % 2));
		}
	}

	// Changing from uniform to burst callbacks (or back) must invalidate
	// stale timing evidence and regain the correct marker-aligned phase.
	for (bool burst_first : {false, true})
	for (unsigned change : {24u, 25u})
	{
		Tracker t;
		uint64_t us = 1000;
		for (unsigned n = 0; n < 80; ++n)
		{
			const bool burst = (n < change) == burst_first;
			if (n) us += burst ? (n % 2 ? 1400 : 33300) : 17350;
			const Picture p = t.observe(n / 2, us);
			if (n == change) assert(p.step == unknown && p.fallback == unknown);
			if (n >= change + 6) assert(p.step == int(n % 2));
		}
	}

	for (int shift : {-1, 1})
	for (uint64_t jitter : {2700ull, 3450ull, 650ull})
	{
		Tracker t;
		unsigned ordinal = 0;
		for (int i = 0; i < 32; ++i)
		{
			const int count = 2 + (i == 12 ? shift : i == 18 ? -shift : 0);
			for (int j = 0; j < count; ++j, ++ordinal)
			{
				const uint64_t when = 1000ull + i * 34700ull + j * (i == 15 ? jitter : 1400ull);
				auto p = t.observe(i,when);
				if (i >= 4) assert(p.step != unknown && i * 2 + p.step == int(ordinal));
			}
		}
	}

	// Every discontinuity invalidates both histories on that callback,
	// remains in Spaced, and reacquires only after complete new pairs.
	for (unsigned fault = 0; fault < 9; ++fault)
	{
		Tracker t;
		for (unsigned n = 0; n < 24; ++n) t.observe(n / 2, 1000ull + n * 10000ull);
		uint32_t marker = 12;
		uint64_t us = 241000;
		if (fault == 0) us = t.last_us; // duplicate clock
		if (fault == 1) us = t.last_us - 1;
		if (fault == 2) us = t.last_us + 60001;
		if (fault == 3) marker = 13; // skipped token
		if (fault == 4) marker = 10; // backwards token
		if (fault == 5) us = t.last_us + 16000; // boundary cadence break
		if (fault == 6) us = t.last_us + 6000;
		if (fault == 7) { marker = 11; us = t.last_us + 16000; } // intra-marker break
		if (fault == 8) { marker = 11; us = t.last_us + 6000; }
		const Picture p = t.observe(marker, us);
		assert(p.active && p.marker == marker && p.step == unknown && p.fallback == unknown);
		assert(!t.gap && !t.frame_gap && t.seen == 1);
		for (unsigned n = 1; n < 20; ++n)
		{
			const Picture q = t.observe(marker + n / 2, us + n * 10000);
			if (n >= 4) assert(q.step == int(n % 2));
		}
	}

	// Impossible source steps must not extrapolate outside [-1,2].
	Tracker overfull;
	for (unsigned n = 0; n < 24; ++n) overfull.observe(n / 2, 1000ull + n * 10000ull);
	for (unsigned n = 0; n < 5; ++n)
	{
		const Picture p = overfull.observe(12, 241000ull + n * 10000ull);
		if (n < 3) assert(p.step == int(n));
		else assert(p.step == unknown);
	}
	puts("PASS 2x tracker: uniform/burst/jitter, +/- shifts 1--6, token wrap, drops, ambiguity bounds and discontinuities");
}

#ifndef SPACED_2X_TRACKER_ONLY

static void test_spaced_2x()
{
	using namespace spaced_2x;
	test_spaced_2x_tracker();
	assert(!g_spaced.load());
	for (int value : {-1,1,0,1,2,1,-1})
	{
		saved_timing = value;
		load_fg_timing();
		assert(g_spaced.load() == (value == 1));
	}
	struct Options { sl::BaseStructure base; uint32_t mode, count; } options{{},1,1};
	g_dlssg_set_options = [](const sl::ViewportHandle &, const sl::BaseStructure &) -> uint32_t { return 0; };
	g_fg_test = 3;
	g_fg_mult = 2;
	for (unsigned most : {0u, 1u, 3u, 5u})
	for (auto format : {DXGI_FORMAT_R8G8B8A8_UNORM, DXGI_FORMAT_R10G10B10A2_UNORM})
	{
		g_fg_most = most;
		g_hud_format = format;
		g_ui_native = format == DXGI_FORMAT_R10G10B10A2_UNORM;
		assert(on_dlssg_set_options({},options.base) == 0 && g_fg_requested.load() == 1);
		for (int mode : {0, 1})
		{
			saved_timing = mode;
			load_fg_timing();
			for (unsigned n = 0; n < 80; ++n)
			{
				const auto p = observe_spaced(n/2,1000+n*9250);
				assert(p.active == (mode == 1));
				if (mode && n >= 4) assert(p.step == int(n%2));
			}
			// No timing pattern should override a saved choice.
			for (unsigned n = 0; n < 80; ++n)
				assert(observe_spaced(40+n/2,741000+n/2*12600+(n%2)*500).active == (mode == 1));
		}
	}
	++g_swapchain_generation;
	assert(observe_spaced(80,1245000).step == unknown);
	g_on = false;
	assert(!observe_spaced(80,1250000).active);
	g_on = true;
	assert(observe_spaced(81,1260000).active);
	g_fg_mult = 4;
	assert(!on_dlssg_set_options({}, options.base) && options.count == 1 && g_fg_requested == 3);
	for (unsigned n = 0; n < 48; ++n)
	{
		auto p = observe_spaced(82+n/4,1270000+n*5000);
		assert(p.active && p.step == unknown);
	}
	g_fg_mult = 0;
	assert(!on_dlssg_set_options({},options.base) && g_fg_requested == 1);
	options.mode = 0;
	assert(!on_dlssg_set_options({},options.base) && !observe_spaced(95,1520000).active);
	g_dlssg_set_options = nullptr;
	g_fg_test = 0;
	g_fg_most = 0;
	g_hud_format = DXGI_FORMAT_UNKNOWN;
	g_ui_native = false;
	saved_timing = -1;
	load_fg_timing();

	// Original uniform-jitter regression, retained alongside the matrix.
	for (int separation = 1; separation <= 6; ++separation)
	for (int shift : {-1,1})
	{
		Tracker t;
		unsigned n = 0;
		for (int i = 0; i < 30; ++i)
		{
			const int count = 2 + (i == 12 ? shift : i == 12+separation ? -shift : 0);
			for (int j = 0; j < count; ++j, ++n)
			{
				const Picture p = t.observe(0xfffffff0u + i, 1+n*9250+(n%3)*230);
				if (n >= 16) assert(p.active && p.step != unknown && 2*i+p.step == int(n));
			}
		}
		assert(t.observe(14,900000).step == unknown);
	}

	// A missing next camera must fall back without borrowing another view.
	const Axes a{{1,0,0},{0,0,1},{0,1,0}};
	Frame prev, cur, next;
	prev.index = 9; prev.has_camera = true; prev.axes = a;
	cur.index = 10; cur.has_camera = true; cur.axes = turned(a,.1,0);
	next.index = 11; next.axes = turned(a,.2,0);
	Axes drawn = cur.axes;
	views::Pose orbit;
	const Picture p{true,10,2,0};
	assert(spaced_camera(p,prev,cur,next,1.0,drawn,orbit) == 0);
	assert(between(drawn.fwd,turned(a,.05,0).fwd) < 1e-6);
	next.has_camera = true;
	assert(spaced_camera(p,prev,cur,next,1.0,drawn,orbit) == 2);
	assert(between(drawn.fwd,turned(a,.15,0).fwd) < 1e-6);
	next.profile.mode = views::Drive;
	assert(spaced_camera(p,prev,cur,next,1.0,drawn,orbit) == 0);
	puts("PASS manual Original and Spaced settings, SDR/HDR, 2x/4x, camera continuity, fallbacks and resets");
}

static void test_turn_latency()
{
	// Three pictures, each consuming one report. A later warp can use
	// older input. Its timestamp already includes the applied delay.
	pc_latency::Tracker t;
	for (bool flip : {false,true})
	for (uint64_t delay : {0ull,12000ull})
	{
		t.reset(0, 100);
		t.present(true, 1, 0, 0, 1000);
		for (unsigned n = 1; n <= 3; ++n)
		{
			const uint64_t now = n * 20000 + delay + 5000;
			t.present(true, n+1, n, n, now);
			t.observe(n, flip ? now-1000 : 0, now,
				[](uint64_t n) { return n; },
				[delay](uint64_t n) { return n*20000 + delay + 2000; },
				[](uint64_t n) { return n*20000; });
		}
		const auto r = t.sample(100000);
		assert(r.us == (flip ? 4000 : 2000)+delay && r.flip == flip);
		assert(!t.sample(600000).us);
	}
	puts("PASS turn latency includes applied delay once for GPU and refresh estimates");
}
#endif
