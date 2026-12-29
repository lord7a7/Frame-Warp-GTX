#pragma once
#include <cassert>

// Included by the GTX build of tests/camera.cpp. Exercise the production
// sampler, target builder, late rewrite and both 4x4 matrices, not a port.
static void test_generated_motion()
{
	using namespace gtx_motion;
	const Axes normal{{1,0,0},{0,0,1},{0,1,0}};
	for (int choice : {-1, 0, 1, 0, -1})
	{
		saved_motion = choice;
		saved_tips = choice == -1 ? -1 : 1 - choice;
		load_fg_timing();
		assert(g_even_motion.load() == (choice != 0));
		assert(g_weapon_tips.load() == (saved_tips != 0));
		assert((weapon_reach(.5f, 0.f, true) == .5f) == (saved_tips == 0));
	}
	const int previous_delay = g_input_delay_ms.load();
	const auto reports = g_arrived_count.load();
	assert(reports == 0);
	const auto expect_matrix = [](const Own &o, const Axes &target) {
		float rendered[16], aimed[16], expect[32];
		world_to_view(o.rendered, rendered);
		world_to_view(target, aimed);
		Latewarp::buildMatrixBuffer(expect, aimed, o.view_to_clip, rendered, o.view_to_clip);
		for (int i = 0; i < 32; ++i)
			assert(std::isfinite(o.map[i]) && std::abs(o.map[i] - expect[i]) < 2e-6);
	};

	unsigned tests = 0;
	for (uint32_t size : {2u, 3u})
	for (uint32_t period : {12000u, 18000u, 34200u, 48000u, 60000u})
	for (int delay : {0, 10, 30})
	for (int direction : {-1, 1})
	for (int delivery : {0, 1, 2}) // even, burst, partly separated
	for (double sway : {0.0, 0.013})
	for (double ahead : {0.0, 0.009})
	{
		g_input_delay_ms.store(delay);
		g_late_motion = {};
		g_gate_motion = {};
		Track initial;
		const uint64_t start = 3000000;
		const double gain = direction * 0.00010;
		const int64_t advance = period / 100;
		const double base = 0.03, tilt = 0.01;
		const Axes old_pose = turned(normal,base + ahead,tilt);
		const Axes new_pose = turned(normal,base + ahead + gain * advance + sway,tilt);
		uint64_t sample = 0;
		for (unsigned k = 0; k <= size; ++k)
		{
			const unsigned ordinal = k ? k : size;
			const uint64_t offset = !k ? 0 : delivery == 0 ? k * period / size :
				delivery == 1 ? period - (size - k) * 700 : (period + k * period / size) / 2;
			const int64_t counts = offset / 100;
			const uint64_t now = start + offset;
			const double f = double(k) / size;
			const double part_of_input = k == 0 ? 0 : std::clamp((f * period) / offset, f, 1.0);
			const int64_t raw = 580 + counts;
			const int64_t consumed = 500 + (k ? advance : 0);
			const double src_shift = (raw - consumed) * gain - ahead;
			const double expected_turn = 80 * gain - ahead + gain * (part_of_input * counts - f * advance);
			Own o;
			float map[32] = {};
			o.map = map;
			o.again = o.again_mouse = true;
			o.picture = {300ull + k, period, 17, k ? 0u : UINT32_MAX, 2u, ordinal, size, delay, true};
			o.axes = k ? new_pose : old_pose;
			o.rendered = k == size || !k ? o.axes : partway(old_pose, new_pose, f);
			o.per_count[0] = gain;
			o.lead[0] = ahead;
			o.base[0] = consumed;
			o.view_to_clip[0] = o.view_to_clip[5] = o.view_to_clip[10] = o.view_to_clip[15] = 1;
			o.handed_us = now - 12000;
			o.turn[0] = src_shift;
			const double delta[2] = {double(raw - consumed),0};
			const auto pose = picture_aim(o.picture, now, o.base, delta, o.per_count, o.turn);
			Axes target = turned(o.axes, src_shift, 0);
			assert(picture_target(initial, pose, o.rendered, target) == (k && k < size));
			initial.commit(pose);
			const Axes expected = turned(o.rendered, expected_turn, 0);
			assert(std::abs(wrapped(heading_of(expected.fwd) - heading_of(target.fwd))) < 1e-9);
			g_arrived[++sample].sum_x = raw;
			g_arrived[sample].us = now - delay * 1000;
			const uint64_t correct = sample;
			if (delay)
			{
				g_arrived[++sample].sum_x = 8440;
				g_arrived[sample].us = now;
			}
			g_arrived_count.store(sample);
			uint64_t selected = 0;
			assert(aim_again(o,now,&selected) && selected == correct);
			expect_matrix(o,expected);
			if (k == 0 || k == size)
				expect_matrix(o,turned(o.axes, src_shift, 0));
			++tests;
		}
		assert(g_gate_motion.stats.adjusted == size - 1 && g_gate_motion.stats.between == 1);
		assert(g_gate_motion.stats.within == size - 1 && g_gate_motion.stats.fallback == 0);
		if (delivery < 2) assert(g_gate_motion.stats.short_gaps == (delivery ? size - 1 : 0));
	}
	printf("PASS %u production initial and late matrices: 2x/3x, burst, even, mixed, lead, sway, input delay, endpoint and wrap\n", tests);

	Track t;
	Aim real;
	real.us = 100000;
	real.picture = {90,34000,10,30,1,2,2,0,true};
	real.gain[0] = .0003;
	t.commit(real);
	Aim a = real;
	a.us += 33000;
	a.picture.present++;
	a.picture.marker++;
	a.picture.part = 1;
	a.turn[0] = 0.024;
	a.sum[0] = 120;
	Correction c;
	assert(t.resolve(a,c));
	for (int fault = 0; fault < 16; ++fault)
	{
		auto b = a;
		switch(fault)
		{
		case 0: b.picture.part = 2; break;
		case 1: b.picture.part = 0; break;
		case 2: ++b.picture.marker; break;
		case 3: ++b.picture.generation; break;
		case 4: ++b.picture.epoch; break;
		case 5: ++b.picture.present; break;
		case 6: b.picture.size = 3; break;
		case 7: b.picture.enabled = false; break;
		case 8: ++b.picture.delay_ms; break;
		case 9: b.us += 90000; break;
		case 10: b.us = real.us; break;
		case 11: b.us = real.us + 500; break;
		case 12: b.gain[0] = 0; break;
		case 13: b.turn[0] = NAN; break;
		case 14: b.sum[0] = INT64_MAX; break;
		case 15: b.picture.period_us = 0; break;
		}
		assert(!t.resolve(b,c));
	}
	const Axes pole = turned(normal,0,1.39);
	Axes target{};
	a.turn[1] = 0.10;
	assert(picture_target(t,a,pole,target) && std::abs(pitch_of(target.fwd)-1.4) < 1e-8);
	assert(!picture_target(t,a,turned(normal,0,1.41),target));
	t.commit({});
	assert(!t.resolve(a,c));
	real.picture.size = real.picture.part = 3;
	t.commit(real);
	a.picture.size = 3;
	a.picture.part = 2;
	a.picture.present++;
	assert(!t.resolve(a,c));
	// Delayed input clamped to its own source-time floor. A second
	// interpolation toward the preceding report used to turn behind it.
	t = {};
	real.picture.size = real.picture.part = 2;
	real.picture.delay_ms = 40;
	real.gain[0] = .0001;
	real.sum[0] = 1000;
	t.commit(real);
	g_arrived[1].us = 60000; g_arrived[1].sum_x = 1000;
	g_arrived[2].us = 92000; g_arrived[2].sum_x = 1100;
	g_arrived[3].us = 110000; g_arrived[3].sum_x = 1200;
	g_arrived[4].us = 130000; g_arrived[4].sum_x = 1300;
	g_arrived_count = 4;
	g_input_delay_ms = 40;
	Own limited;
	float map[32]{};
	limited.map = map;
	limited.again = limited.again_mouse = true;
	limited.picture = {91,34000,10,31,1,1,2,40,true};
	limited.base[0] = 1200;
	limited.per_count[0] = .0001;
	limited.took = 1;
	limited.floor_us = 92000;
	limited.axes = turned(normal,.02,0);
	limited.rendered = turned(normal,.01,0);
	limited.view_to_clip[0] = limited.view_to_clip[5] = limited.view_to_clip[10] = limited.view_to_clip[15] = 1;
	g_late_motion = t;
	uint64_t chosen = 0;
	assert(aim_again(limited,132000,&chosen) && chosen == 2);
	expect_matrix(limited,limited.rendered);
	// In 3x the fallback must use the old offset if this clock did not
	// observe the real endpoint or the gain changed during the group.
	g_input_delay_ms = 0;
	limited.picture = {91,51000,10,31,1,1,3,0,true};
	limited.rendered = turned(normal,.02/3,0);
	limited.earlier_us = 34000;
	g_late_motion = {};
	assert(aim_again(limited,132000,&chosen) && chosen == 2);
	expect_matrix(limited,turned(normal,.01,0));
	real.picture = {90,51000,10,30,1,3,3,0,true};
	real.gain[0] = .00015;
	g_late_motion.commit(real);
	assert(aim_again(limited,132000,&chosen) && chosen == 2);
	expect_matrix(limited,turned(normal,.01,0));
	real.gain[0] = .0001;
	g_late_motion.commit(real);
	assert(aim_again(limited,132000,&chosen) && chosen == 4);
	expect_matrix(limited,turned(normal,.03*17000/32000,0));
	limited.took = 6;
	assert(!aim_again(limited,132000));
	limited.took = 1;
	g_arrived_count = ARRIVED + 10;
	assert(!aim_again(limited,132000));
	puts("PASS late source floor, 3x legacy fallback, corrected selection and expired input rejection");
	g_input_delay_ms.store(previous_delay);
	g_arrived_count.store(reports);
	g_gate_motion = {};
	g_late_motion = {};
	g_final = {};
	puts("PASS missing frames, halted clocks, hitch, trust/FOV epochs, invalid samples, pitch limit, toggle and skipped triple");
}

static void test_fence_samples()
{
	FenceSample sample;
	sample.reset(7, 123);
	sample.update(7, 129);
	sample.finish(7, 7001);
	assert(sample.selection(7) == 129 && sample.completion(7) == 7001);
	sample.reset(71, 333);
	assert(!sample.selection(7) && !sample.completion(7) && !sample.completion(71));
	// A stale completion and camera selection cannot resurrect the old slot.
	sample.update(7, 555);
	sample.finish(7, 9000);
	assert(sample.selection(71) == 333 && !sample.completion(71) && !sample.completion(7));
	sample.update(71, 444);
	sample.finish(71, 12000);
	assert(sample.selection(71) == 444 && sample.completion(71) == 12000);
	sample.reset(71, 0);
	assert(!sample.selection(71) && !sample.completion(71));
	puts("PASS fence observations reject stale reports, completion wrap and a cancelled wait");
}

// Test with actual command lists and upload/readback, while the software
// GPU waits on exactly the same gate as the production path. The writer
// stalls on the movement mutex *after* taking its private camera copy.
static void test_gate_buffers(ID3D12CommandQueue *queue, HANDLE ready)
{
	Own slots[4];
	ComPtr<ID3D12Resource> result[4];
	auto buffer = [](D3D12_HEAP_TYPE type, D3D12_RESOURCE_STATES state, ComPtr<ID3D12Resource> &resource) {
		D3D12_HEAP_PROPERTIES props = {};
		props.Type = type;
		D3D12_RESOURCE_DESC desc = {};
		desc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
		desc.Width = 256;
		desc.Height = desc.DepthOrArraySize = desc.MipLevels = desc.SampleDesc.Count = 1;
		desc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
		assert(SUCCEEDED(g_device->CreateCommittedResource(&props, D3D12_HEAP_FLAG_NONE, &desc, state, nullptr, IID_PPV_ARGS(&resource))));
	};
	for (unsigned i = 0; i < 4; ++i)
	{
		auto &slot = slots[i];
		assert(slot.commands.create(g_device));
		for (unsigned j = 0; j < i; ++j)
			assert(slots[j].commands.native != slot.commands.native && slots[j].commands.allocator != slot.commands.allocator);
		buffer(D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, slot.buffer);
		buffer(D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, result[i]);
		void *map = nullptr;
		D3D12_RANGE none = {};
		assert(SUCCEEDED(slot.buffer->Map(0, &none, &map)));
		slot.map = static_cast<float *>(map);
		slot.axes = slot.rendered = Axes{{1,0,0},{0,0,1},{0,1,0}};
		slot.view_to_clip[0] = slot.view_to_clip[5] = slot.view_to_clip[10] = slot.view_to_clip[15] = 1;
		slot.again = true;
	}

	GateGuard guard;
	guard.wake = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	assert(guard.wake);
	std::thread watchdog([&] { guard_gates(&guard); });
	auto submit = [&](unsigned i, uint64_t gate) {
		auto &slot = slots[i];
		assert(fence_ready(g_fence.Get(), slot.sent, nullptr) && slot.commands.reset());
		slot.handed_us = slot.aimed_us = now_us();
		slot.turn[0] = .048 + .01 * i;
		std::fill_n(slot.map, 32, float(10 + i));
		slot.commands.list->CopyBufferRegion(result[i].Get(), 0, slot.buffer.Get(), 0, 128);
		assert(SUCCEEDED(slot.commands.list->Close()));
		const uint64_t signal = gate * 2 - 1;
		g_sent_gate[signal % 64] = gate;
		g_gate_signal[gate % 64] = signal;
		g_gate_at_us[gate % 64] = now_us();
		g_gates.store(gate);
		assert(SUCCEEDED(queue->Signal(g_fence.Get(), signal)));
		assert(SUCCEEDED(queue->Wait(g_gate.Get(), gate)));
		ID3D12CommandList *list = slot.commands.native;
		queue->ExecuteCommandLists(1, &list);
		slot.sent = signal + 1;
		assert(SUCCEEDED(queue->Signal(g_fence.Get(), slot.sent)));
	};
	auto read = [&](unsigned i, const float *expected) {
		assert(fence_ready(g_fence.Get(), slots[i].sent, ready));
		D3D12_RANGE first = {0,128}, none = {};
		void *mapped = nullptr;
		assert(SUCCEEDED(result[i]->Map(0, &first, &mapped)));
		assert(memcmp(mapped, expected, 128) == 0);
		result[i]->Unmap(0, &none);
	};

	// Backlog on four different command lists, with no allocator recycling.
	uint64_t base = g_gates.load() + 1;
	for (unsigned i = 0; i < 4; ++i) submit(i, base + i);
	for (const auto &slot : slots) assert(!fence_ready(g_fence.Get(), slot.sent, nullptr));
	for (unsigned i = 0; i < 4; ++i)
	{
		auto &slot = slots[i];
		const uint64_t signal = slot.sent - 1;
		assert(fence_ready(g_fence.Get(), signal, ready));
		LateResult expected;
		assert(calculate_aim(slot, now_us(), expected));
		assert(expected.matrices[0] != float(10 + i));
		service_gate(signal, now_us(), slot);
		read(i, expected.matrices);
		const auto &t = g_gate_trace[(base + i) % 64];
		assert(t.gate == base + i && t.acquired >= t.observed && t.written >= t.acquired && t.released >= t.written);
	}

	const uint64_t gate = base + 4, signal = 2 * gate - 1;
	const uint64_t forced = g_gates_forced.load(), cancelled = g_gate_cancelled.load();
	std::unique_lock<std::mutex> movement(g_next_lock);
	slots[0].place = true;
	submit(0, gate);
	assert(fence_ready(g_fence.Get(), signal, ready));
	std::thread late([&] { service_gate(signal, now_us(), slots[0]); });
	const ULONGLONG end = GetTickCount64() + 3000;
	for (;;)
	{
		EnterCriticalSection(&g_late_lock);
		const auto t = g_gate_trace[gate % 64];
		LeaveCriticalSection(&g_late_lock);
		if (t.gate == gate && t.acquired) break;
		assert(GetTickCount64() < end);
		Sleep(1);
	}
	assert(guard.notify());
	float initial[32];
	std::fill_n(initial, 32, 10.f);
	read(0, initial);
	// Reuse the slot after actual GPU completion. A late calculation
	// returning after reuse must not write a single byte to the new slot.
	std::fill_n(slots[0].map, 32, 37.f);
	movement.unlock();
	late.join();
	guard.stop = true;
	SetEvent(guard.wake);
	watchdog.join();
	CloseHandle(guard.wake);
	assert(g_gates_forced.load() == forced + 1 && g_gate_cancelled.load() == cancelled + 1);
	const auto &trace = g_gate_trace[gate % 64];
	assert(trace.gate == gate && !trace.written && trace.released >= trace.acquired);
	assert(strcmp(trace.reason, "guard") == 0);
	for (unsigned i=0; i<32; ++i) assert(slots[0].map[i] == 37.f);
	for (auto &slot : slots) slot.buffer->Unmap(0, nullptr);
	puts("PASS four queued D3D12 copies, exact late matrix readback, real guard release under mutex stall, safe buffer reuse");
}

// Hold a real lock on a competing thread. The timeout is only a deadlock
// backstop. A passing callback must return while that lock is still held.
template<class Work>
static void while_held(std::mutex &mutex, Work work)
{
	HANDLE entered = CreateEventW(nullptr, TRUE, FALSE, nullptr);
	HANDLE leave = CreateEventW(nullptr, TRUE, FALSE, nullptr);
	assert(entered && leave);
	DWORD result = WAIT_FAILED;
	std::thread other([&]() {
		std::lock_guard<std::mutex> lock(mutex);
		SetEvent(entered);
		result = WaitForSingleObject(leave, 3000);
	});
	assert(WaitForSingleObject(entered, 3000) == WAIT_OBJECT_0);
	work();
	SetEvent(leave);
	other.join();
	assert(result == WAIT_OBJECT_0);
	CloseHandle(entered);
	CloseHandle(leave);
}

static void test_present_safety(ID3D12CommandQueue *queue, HANDLE event)
{
	auto sample = texture(DXGI_FORMAT_R8G8B8A8_UNORM, 8, 8, D3D12_RESOURCE_FLAG_NONE);
	assert(sample && !g_over_window.load() && !t_presenting);
	g_hudless = Layer{};
	g_ui = Layer{};
	const auto tag = [&](Layer &layer) {
		layer.fresh = true;
		layer.pass = g_layer_pass.load();
		layer.held = sample.Get();
		layer.held_state = REST;
	};

	// Real callback bypasses. The marker must advance even though the
	// losing callback cannot acquire the owner's lock or use its globals.
	tag(g_hudless);
	g_ui.copy = sample;
	g_ui.pass = g_hudless.pass;
	g_ui.fresh = g_ui.copied = true;
	while_held(g_present_owner, []() {
		on_present(nullptr, nullptr, nullptr, nullptr, 0, nullptr);
	});
	assert(g_drain_requested.exchange(false));
	assert(g_layer_pass.load() == g_hudless.pass + 1);
	take_present_layers(g_layer_pass.fetch_add(1));
	assert(!g_present_held[0] && !g_present_hudless && !g_present_ui && !g_hudless.copy);
	assert(!g_hudless.fresh && !g_ui.fresh);
	tag(g_hudless);
	t_presenting = true;
	on_present(nullptr, nullptr, nullptr, nullptr, 0, nullptr);
	t_presenting = false;
	const uint64_t old = g_layer_pass.fetch_add(1);
	tag(g_ui); // Newer than the callback now finishing.
	assert(!accepts_tag(g_ui, old, true) && !accepts_tag(g_ui, old, false));
	assert(!accepts_tag(g_hudless, old, true));
	assert(accepts_tag(g_ui, g_layer_pass.load(), true));
	take_present_layers(old);
	assert(!g_present_hudless && !g_present_ui && g_ui.fresh);
	take_present_layers(g_layer_pass.fetch_add(1));
	assert(g_present_held[1].Get() == sample.Get() && g_present_ui && !g_ui.fresh && !g_ui.held);
	assert(g_present_ui->GetDesc().Format == sample->GetDesc().Format);
	take_present_layers(g_layer_pass.fetch_add(1));
	assert(!g_present_held[1] && !g_present_ui);
	puts("PASS skipped, reentrant and concurrent Present tag lifetimes, newer held tag and single-use copy");

	// Give the tag sole ownership. The game and callback drop their
	// references before the copy is allowed to execute.
	g_set_tag = [](const sl::ViewportHandle &, const sl::ResourceTag *, uint32_t, void *) -> uint32_t { return 0; };
	sl::Resource native = {};
	auto original = texture(DXGI_FORMAT_R8G8B8A8_UNORM, 16, 8, D3D12_RESOURCE_FLAG_NONE);
	native.native = original.Get();
	native.state = REST;
	sl::ResourceTag deferred = {};
	deferred.resource = &native;
	deferred.type = sl::BUFFER_UI;
	deferred.lifecycle = sl::VALID_UNTIL_PRESENT;
	assert(on_set_tag({}, &deferred, 1, nullptr) == 0);
	original.Reset();
	take_present_layers(g_layer_pass.fetch_add(1));
	assert(g_present_held[1].Get() == native.native && g_present_ui->GetDesc().Width == 16);
	Commands copy;
	assert(copy.create(g_device) && copy.reset());
	LayerCopies copies;
	copies.record(1, copy.list.Get(), g_present_ui.Get(), std::move(g_present_held[1]), REST);
	assert(SUCCEEDED(copy.list->Close()));
	auto &slot = g_own[0];
	slot.layers = std::move(copies);
	ComPtr<ID3D12Fence> start;
	assert(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&start))));
	assert(SUCCEEDED(queue->Wait(start.Get(), 1)));
	ID3D12CommandList *cmd[] = {copy.native};
	queue->ExecuteCommandLists(1, cmd);
	slot.sent = g_sent = g_fence->GetCompletedValue() + 1;
	assert(SUCCEEDED(queue->Signal(g_fence.Get(), slot.sent)));
	g_ui = Layer{};
	g_present_ui.Reset();
	assert(!forget_picture(false) && slot.layers.source[1].Get() == native.native && slot.layers.destination[1]);
	assert(SUCCEEDED(start->Signal(1)) && fence_ready(g_fence.Get(), slot.sent, event));
	assert(forget_picture(false) && !slot.layers.source[1] && !slot.layers.destination[1]);
	tag(g_hudless);
	expire_layers(g_layer_pass.fetch_add(1));
	assert(!g_hudless.held && !g_hudless.fresh);
	g_set_tag = nullptr;
	puts("PASS tag-to-slot ownership across a delayed D3D12 copy, old producer rejection and teardown");

	// A failed auxiliary marker cannot poison its producer's normal
	// timeline. Simulate rejection, then issue the real marker behind
	// a blocked WARP queue. A different queue may not prove retirement.
	ComPtr<ID3D12Fence> done, release;
	assert(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&done))));
	assert(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&release))));
	D3D12_COMMAND_QUEUE_DESC desc = {};
	ComPtr<ID3D12CommandQueue> replacement;
	assert(SUCCEEDED(g_device->CreateCommandQueue(&desc, IID_PPV_ARGS(&replacement))));
	int calls = 0;
	const auto reject = [&](ID3D12CommandQueue *owner, ID3D12Fence *fence, uint64_t value) {
		assert(owner == queue && fence == done.Get() && value == 1);
		++calls;
		return E_FAIL;
	};
	AuxiliarySubmission held;
	assert(!held.mark(queue, done.Get(), 1, reject) && calls == 2);
	held.kept[0] = sample;
	assert(!held.retire(nullptr, reject) && calls == 3 && held.kept[0]);
	assert(g_drain_requested.exchange(false));
	assert(SUCCEEDED(queue->Wait(release.Get(), 1)));
	assert(!held.retire(nullptr, AuxiliarySubmission::signal) && held.queued && held.kept[0]);
	assert(!held.retire(nullptr, reject) && calls == 3);
	assert(SUCCEEDED(replacement->Signal(release.Get(), 1)));
	assert(held.retire(event, AuxiliarySubmission::signal));
	assert(!held.kept[0] && !held.owner && !held.fence && !held.target && !held.queued);
	assert(held.mark(queue, done.Get(), 2, [&](auto *q, auto *f, uint64_t value) {
		return ++calls == 4 ? E_FAIL : q->Signal(f, value);
	}));
	assert(calls == 5 && !held.owner && fence_ready(done.Get(), 2, event));
	puts("PASS auxiliary Signal retry and rejection, retained resources, same-queue proof behind GPU wait");

	g_output = sample;
	g_picture_like[0] = g_picture_like[1] = 8;
	const uint64_t epoch = g_epoch.load();
	for (auto *lock : {&g_ngx_lock, &g_taken_lock})
		while_held(*lock, [&]() {
			assert(!forget_picture(false) && g_picture_pending);
			assert(g_epoch.load() == epoch && g_output.Get() == sample.Get());
		});
	g_plain_fence = done;
	g_plain_sent = 3;
	tag(g_hudless);
	g_layer_pass.fetch_add(1); // on_present enters but the deferred drain skips.
	assert(!forget_picture(false) && g_picture_pending && g_output && g_picture_like[0] == 8);
	assert(SUCCEEDED(queue->Signal(done.Get(), 3)) && fence_ready(done.Get(), 3, event));
	assert(forget_picture(false) && !g_picture_pending && !g_output && !g_picture_like[0]);
	take_present_layers(g_layer_pass.fetch_add(1));
	assert(!g_hudless.copy && !g_hudless.held && !g_present_hudless);

	// Unmarked extra work stays owned while the base picture can reset.
	// No CPU fence shortcut, even if another picture has already drained.
	assert(SUCCEEDED(queue->Wait(release.Get(), 2)));
	uint64_t target = 3;
	for (auto *stalled : {&g_plain_stranded, &g_bare_stranded, &g_over_stranded})
	{
		++target;
		assert(!stalled->mark(queue, done.Get(), target, [](auto *,auto *,uint64_t) { return E_FAIL; }));
		stalled->kept[0] = sample;
		g_output = sample;
		assert(forget_picture(false) && !g_output && !g_picture_pending);
		assert(stalled->queued && stalled->kept[0] && !fence_ready(done.Get(), target, nullptr));
	}
	assert(SUCCEEDED(release->Signal(2)) && fence_ready(done.Get(), target, event));
	assert(forget_picture(false) && !g_plain_stranded.owner && !g_bare_stranded.owner && !g_over_stranded.owner);
	g_drain_requested = false;
	g_plain_sent = 0;
	g_plain_fence.Reset();
	assert(SUCCEEDED(g_device->GetDeviceRemovedReason()));
	puts("PASS nonblocking drain on both contended locks, pending fence, unchanged dimensions, three quarantined auxiliaries");
}

// Use the software D3D12 device created by test_hud. These are real queue
// waits, independent of the installed game and its graphics card.
static void test_gate_recovery()
{
	InitializeCriticalSection(&g_late_lock);
	D3D12_COMMAND_QUEUE_DESC desc = {};
	ComPtr<ID3D12CommandQueue> queue;
	assert(SUCCEEDED(g_device->CreateCommandQueue(&desc, IID_PPV_ARGS(&queue))));
	assert(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_fence))));
	assert(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_gate))));
	const HANDLE ready = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	const HANDLE stale = CreateEventW(nullptr, FALSE, TRUE, nullptr);
	assert(ready && stale && !fence_ready(g_fence.Get(),1,stale,0));
	assert(!fence_ready(g_fence.Get(),1,ready,1));
	assert(!fence_ready(nullptr,1,ready,0));
	assert(fence_ready(nullptr,0,ready,0));
	Own own;
	float map[32] = {};
	own.map = map;
	own.again = true;
	own.axes = own.rendered = Axes{{1,0,0},{0,0,1},{0,1,0}};
	own.turn[0] = .17;
	own.view_to_clip[0] = own.view_to_clip[5] = own.view_to_clip[10] = own.view_to_clip[15] = 1;
	GateCheck check;
	const auto forced_start = g_gates_forced.load();
	for (uint64_t gate = 1; gate <= 192; ++gate)
	{
		const uint64_t signal = gate * 2 - 1;
		const uint64_t start = now_us();
		std::fill_n(map, 32, 17.0f);
		g_sent_gate[signal % 64] = gate;
		g_gate_at_us[gate % 64] = start;
		g_gate_signal[gate % 64] = signal;
		g_gates.store(gate);
		// A previous ring entry with the same slot cannot open this gate.
		if (signal > 64) service_gate(signal - 64, start, own);
		open_stale_gates(start + 50000, &check);
		open_stale_gates(start + 90000, &check);
		assert(g_gate->GetCompletedValue() == gate - 1 && map[0] == 17);
		assert(SUCCEEDED(queue->Signal(g_fence.Get(),signal)));
		assert(SUCCEEDED(queue->Wait(g_gate.Get(),gate)));
		assert(SUCCEEDED(queue->Signal(g_fence.Get(),signal + 1)));
		assert(fence_ready(g_fence.Get(),signal,ready));
		assert(g_fence->GetCompletedValue() == signal);
		const auto work = [&]() { service_gate(signal, now_us(), own); };
		open_stale_gates(start + 100000, &check);
		open_stale_gates(start + 115999, &check);
		assert(g_gate->GetCompletedValue() == gate - 1);
		switch (gate % 4)
		{
		case 0: work(); assert(map[0] != 17); break;
		case 1: open_stale_gates(start + 116000,&check); assert(map[0] == 17); break;
		case 2: open_stale_gates(start + 250000); assert(map[0] == 17); break;
		case 3:
		{
			std::thread writer(work);
			open_stale_gates(start + 120000, &check);
			writer.join();
			break;
		}
		}
		assert(fence_ready(g_fence.Get(),signal+1,ready));
		assert(g_gate->GetCompletedValue() == gate);
		// A delayed late-aim wake cannot modify a released constant buffer.
		float prior[32];
		memcpy(prior,map,sizeof(map));
		own.turn[0] *= -1;
		work();
		assert(!memcmp(prior,map,sizeof(map)));
	}
	const auto forced = g_gates_forced.load() - forced_start;
	assert(forced >= 96 && forced <= 144);
	assert(SUCCEEDED(g_device->GetDeviceRemovedReason()));
	test_fence_samples();
	test_gate_buffers(queue.Get(), ready);
	test_present_safety(queue.Get(), ready);
	CloseHandle(ready);
	CloseHandle(stale);
	DeleteCriticalSection(&g_late_lock);
	puts("PASS D3D12 gate release over 192 submissions: timeout, stale events, wrap, late writer race, stalled Present and long stop");
}
