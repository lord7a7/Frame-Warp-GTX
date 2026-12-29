#pragma once

// Optional hardware regression. The first-person source has a fixed world
// line and a separately animated, masked foreground marker. Exercise the
// real report selector, late aim, production D3D12 backend and pixel output
// with the burst spacing seen in the game logs. No swap chain or pacing.
static void test_cadence_gpu()
{
	ComPtr<IDXGIFactory4> factory;
	ComPtr<IDXGIAdapter1> adapter;
	assert(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))));
	DXGI_ADAPTER_DESC1 info = {};
	for (UINT i = 0; ; ++i)
	{
		assert(SUCCEEDED(factory->EnumAdapters1(i, adapter.ReleaseAndGetAddressOf())));
		assert(SUCCEEDED(adapter->GetDesc1(&info)));
		if (info.VendorId == 0x10de && !(info.Flags & DXGI_ADAPTER_FLAG_SOFTWARE)) break;
	}
	printf("D3D12 motion replay on %ls\n", info.Description);
	ComPtr<ID3D12Device> device;
	assert(SUCCEEDED(D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device))));
	auto *previous_device = g_device;
	g_device = device.Get();
	D3D12_COMMAND_QUEUE_DESC q = {};
	ComPtr<ID3D12CommandQueue> queue;
	ComPtr<ID3D12Fence> done;
	assert(SUCCEEDED(device->CreateCommandQueue(&q, IID_PPV_ARGS(&queue))));
	assert(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&done))));
	HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	assert(event);
	Commands commands;
	assert(commands.create(device.Get()));
	Latewarp shader;
	assert(shader.init(device.Get(), L"", L""));

	constexpr UINT width = 1920, height = 1080, row = width * 4, mask_pitch = (width + 255) & ~255;
	constexpr UINT line_y = 420, gun_y = 750;
	constexpr UINT image_bytes = row * height, input_bytes = image_bytes + mask_pitch * height;
	auto buffer = [&](UINT bytes, bool read) {
		D3D12_HEAP_PROPERTIES heap = {};
		heap.Type = read ? D3D12_HEAP_TYPE_READBACK : D3D12_HEAP_TYPE_UPLOAD;
		D3D12_RESOURCE_DESC d = {};
		d.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
		d.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
		d.Width = bytes;
		d.Height = d.MipLevels = d.DepthOrArraySize = d.SampleDesc.Count = 1;
		ComPtr<ID3D12Resource> result;
		assert(SUCCEEDED(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &d,
			read ? D3D12_RESOURCE_STATE_COPY_DEST : D3D12_RESOURCE_STATE_GENERIC_READ,
			nullptr, IID_PPV_ARGS(&result))));
		return result;
	};
	constexpr auto rgba = DXGI_FORMAT_R8G8B8A8_UNORM;
	auto scene = texture(rgba, width, height, D3D12_RESOURCE_FLAG_NONE);
	auto mask = texture(DXGI_FORMAT_R8_UNORM, width, height, D3D12_RESOURCE_FLAG_NONE);
	auto output = texture(rgba, width, height, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);
	auto upload = buffer(input_bytes, false), pixels = buffer(row * 2, true), camera = buffer(256, false);
	assert(scene && mask && output);
	uint8_t *source = nullptr;
	float *constants = nullptr;
	const D3D12_RANGE empty{0,0};
	assert(SUCCEEDED(upload->Map(0, &empty, reinterpret_cast<void **>(&source))));
	assert(SUCCEEDED(camera->Map(0, &empty, reinterpret_cast<void **>(&constants))));
	memset(source, 0, input_bytes);
	WarpInputs in{};
	in.colour = scene.Get();
	in.noWarpMask = mask.Get();
	in.matrixBuffer = camera.Get();
	in.output = output.Get();
	in.width = in.maskWidth = width;
	in.height = in.maskHeight = height;
	in.depthInverted = true;
	uint64_t frames = 0;
	auto draw = [&](double centre, int gun) {
		// A narrow stripe with fractional coverage allows subpixel centroid
		// measurements. Both rows stay far from border reconstruction.
		for (UINT y = line_y-10; y <= line_y+10; ++y)
			for (UINT x = 0; x < width; ++x)
				source[y*row+4*x] = uint8_t(255 * std::clamp(2.5 - std::abs(x-centre), 0.0, 1.0) + .5);
		for (UINT y = gun_y-12; y <= gun_y+12; ++y)
			for (int x = 0; x < int(width); ++x)
			{
				source[y*row+4*x+1] = std::abs(x-gun) <= 5 ? 255 : 0;
				source[image_bytes+y*mask_pitch+x] = std::abs(x-gun) <= 9 ? 255 : 0;
			}
		assert(commands.reset());
		auto *list = commands.list.Get();
		auto change = [&](ID3D12Resource *t, D3D12_RESOURCE_STATES a, D3D12_RESOURCE_STATES b) {
			auto barrier = transition(t, a, b);
			list->ResourceBarrier(1, &barrier);
		};
		auto send = [&](ID3D12Resource *t, UINT offset, UINT pitch, DXGI_FORMAT fmt) {
			D3D12_TEXTURE_COPY_LOCATION dst = {}, src = {};
			dst.pResource = t;
			dst.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
			src.pResource = upload.Get();
			src.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
			src.PlacedFootprint = {offset, {fmt, width, height, 1, pitch}};
			change(t, REST, D3D12_RESOURCE_STATE_COPY_DEST);
			list->CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr);
			change(t, D3D12_RESOURCE_STATE_COPY_DEST, REST);
		};
		send(scene.Get(), 0, row, rgba);
		send(mask.Get(), image_bytes, mask_pitch, DXGI_FORMAT_R8_UNORM);
		change(output.Get(), REST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
		assert(shader.evaluate(list, in));
		change(output.Get(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_SOURCE);
		for (UINT y : {line_y, gun_y})
		{
			D3D12_TEXTURE_COPY_LOCATION dst = {}, src = {};
			src.pResource = output.Get();
			src.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
			dst.pResource = pixels.Get();
			dst.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
			dst.PlacedFootprint = {y == line_y ? 0u : row, {rgba, width, 1, 1, row}};
			D3D12_BOX box{0,y,0,width,y+1,1};
			list->CopyTextureRegion(&dst, 0, 0, 0, &src, &box);
		}
		change(output.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, REST);
		assert(SUCCEEDED(list->Close()));
		ID3D12CommandList *work[] = {commands.native};
		queue->ExecuteCommandLists(1, work);
		assert(SUCCEEDED(queue->Signal(done.Get(), ++frames)) && fence_ready(done.Get(), frames, event));
		uint8_t *data = nullptr;
		assert(SUCCEEDED(pixels->Map(0, nullptr, reinterpret_cast<void **>(&data))));
		double sum = 0, weight = 0;
		for (int x = 0; x < int(width); ++x)
		{
			sum += x * data[4*x];
			weight += data[4*x];
			assert(data[row+4*x+1] == (std::abs(x-gun) <= 5 ? 255 : 0));
		}
		pixels->Unmap(0, &empty);
		assert(weight > 900 && weight < 1120);
		return sum / weight;
	};

	const Axes axes{{1,0,0},{0,0,1},{0,1,0}};
	constexpr unsigned period = 34720;
	const double focal = width/2., mid = focal-.5, yaw = std::atan(45./focal);
	double worst = 0;
	for (unsigned gap : {1370u,1400u,2730u,3450u,period/2})
	for (int direction : {1,-1})
	for (int delay : {0,10})
	{
		const double gain = direction * yaw / period;
		const double lead = 0.004 * direction;
		double pos[2][3] = {};
		for (unsigned even = 0; even < 2; ++even)
		{
			g_input_delay_ms = delay;
			g_late_motion = {};
			g_gate_motion = {};
			for (unsigned part = 0; part < 3; ++part)
			{
				const unsigned at = part == 0 ? 0 : part == 1 ? period-gap : period;
				const uint64_t now = 10000000 + at;
				const int64_t consumed = part ? period : 0;
				const uint64_t sample = 2*part+1;
				g_arrived[sample].us = now-delay*1000;
				g_arrived[sample].sum_x = at;
				g_arrived[sample].sum_y = 0;
				if (delay)
				{
					g_arrived[sample+1].us = now;
					g_arrived[sample+1].sum_x = at+10000;
					g_arrived[sample+1].sum_y = 0;
				}
				g_arrived_count = sample + (delay ? 1 : 0);
				Own o;
				o.map = constants;
				o.again_mouse = o.again = true;
				o.picture = {100+part, period, 17, part ? 91u : 90u, 2, part == 1 ? 1u : 2u, 2, delay, even != 0};
				o.axes = turned(axes, gain*consumed + lead, 0);
				o.rendered = part == 1 ? partway(turned(axes,lead,0),o.axes,.5) : o.axes;
				o.per_count[0] = gain;
				o.base[0] = consumed;
				o.lead[0] = lead;
				o.handed_us = now-24000;
				o.took = 1;
				o.floor_us = part == 1 ? 10000000 + period/2 - 42000 : 0;
				// 90 degree horizontal FOV, reverse depth, row-vector projection.
				o.view_to_clip[0] = o.view_to_clip[11] = 1;
				o.view_to_clip[5] = float(width)/height;
				o.view_to_clip[10] = -.1f / 999.9f;
				o.view_to_clip[14] = 100.f / 999.9f;
				uint64_t used = 0;
				assert(aim_again(o, now, &used) && used == sample);
				const double x = mid + focal * std::tan(lead + direction*yaw*part*.5);
				pos[even][part] = draw(x, 1310+4*part);
				const double angle = even ? direction*yaw*part*.5 : gain*at;
				const double error = std::abs(pos[even][part] - (mid + focal*std::tan(angle)));
				worst = std::max(worst, error);
				if (!(error < .12))
					printf("Projection mismatch at %u/%d/%d/%u/%u: got %.4f expected %.4f\n",
						gap,direction,delay,even,part,pos[even][part],mid+focal*std::tan(angle));
				assert(error < .12);
			}
			assert(g_gate_motion.stats.adjusted == even);
		}
		assert(pos[0][0] == pos[1][0] && pos[0][2] == pos[1][2]);
		const double first = std::abs(pos[1][1]-pos[1][0]), second = std::abs(pos[1][2]-pos[1][1]);
		assert(std::abs(first-second) < .15);
		if (direction == 1 && !delay)
			printf("2x gap %5u us: reference %.3f + %.3f px, even %.3f + %.3f px, protected foreground 4 + 4 px\n",
				gap, pos[0][1]-pos[0][0], pos[0][2]-pos[0][1], first, second);
	}
	assert(SUCCEEDED(device->GetDeviceRemovedReason()));
	shader.releaseFeature();
	upload->Unmap(0, nullptr);
	camera->Unmap(0, nullptr);
	CloseHandle(event);
	g_device = previous_device;
	printf("PASS %llu production D3D12 readbacks at 1920x1080, two directions, two delays, max centroid error %.4f px\n",frames,worst);
}
