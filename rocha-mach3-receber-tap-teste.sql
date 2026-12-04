-- Optional receiving endpoint; never triggers Mach3 or runs G-code.
-- Ship only after regression and review. Existing sending/preview paths unchanged.
begin;
-- Opt-in is distinct from the original metadata-only device scope.
alter table public.rocha_mach3_test_device
  add column load_secret_hash bytea;
alter table public.rocha_mach3_test_device
  add constraint rocha_mach3_load_hash_length check (load_secret_hash is null or octet_length(load_secret_hash)=32);

create function public.rocha_mach3_allow_test_load()
returns boolean language plpgsql volatile security definer set search_path=pg_catalog
as $$
declare u uuid := auth.uid();
begin
  if u is null then raise exception 'Login required' using errcode='28000'; end if;
  update public.rocha_mach3_test_device d set load_secret_hash=d.secret_hash
    where d.owner_id=u and d.expires_at>clock_timestamp();
  return found;
end;
$$;
revoke all on function public.rocha_mach3_allow_test_load() from public, anon, authenticated;
grant execute on function public.rocha_mach3_allow_test_load() to authenticated;

create function public.rocha_mach3_valid_tap_v2(tap text)
returns boolean language plpgsql immutable set search_path=pg_catalog
as $$
declare
  raw text[]; commands text[]; line text; lift text; tokens text[];
  cnt int; i int; exact_stop boolean := false; lifted boolean := false; has_xy boolean := false;
  n text := '-?[0-9]{1,4}\.[0-9]{4}';
  feed text := ' F[0-9]{1,5}\.[0-9]';
  motion text;
begin
  if tap is null or length(tap) < 250 or length(tap) > 500000 then return false; end if;
  raw := string_to_array(replace(tap, E'\r\n', E'\n'), E'\n');
  if cardinality(raw) > 30000 or raw[1] <> '(ROCHA CNC - USINAGEM - SPINDLE LIGA)'
     or not ('(ROCHA CNC Z SEGURO R2)' = any(raw)) then return false; end if;
  foreach line in array raw loop
    if length(line)>200 or line collate "C" ~ '[^ -~]' then return false; end if;
  end loop;
  select array_agg(v order by k) into commands from unnest(raw) with ordinality a(v,k)
    where v <> '' and v !~ '^\([^()]*\)$';
  cnt := coalesce(cardinality(commands),0);
  if cnt < 11 then return false; end if;
  if commands[1:4] is distinct from array['G21 G17 G90 G94 G40 G80','G91.1','G61','M05']
     or commands[6:7] is distinct from array['S18000 M03','G04 P7']
     or commands[cnt-1:cnt] is distinct from array['M05','M30'] then return false; end if;
  lift := commands[5];
  if lift !~ '^G0 Z[0-9]{1,3}\.[0-9]{4}$' then return false; end if;
  if substring(lift from 5)::numeric <= 0 or substring(lift from 5)::numeric > 100
     or commands[cnt-2] <> lift then return false; end if;
  motion := '^(G0 (X'||n||' Y'||n||'|Z'||n||')|G1 (X'||n||' Y'||n||'|Z'||n||')'||feed
         ||'|G[23] X'||n||' Y'||n||' I'||n||' J'||n||feed||')$';
  exact_stop := true; lifted := true;
  for i in 8 .. cnt-3 loop
    line := commands[i];
    if line='G61' then exact_stop:=true; continue; end if;
    if line='G64' then exact_stop:=false; lifted:=false; continue; end if;
    if line !~ motion then return false; end if;
    if line=lift then lifted:=exact_stop;
    elsif line ~ '^G[0-3] Z' then lifted:=false;
    elsif line ~ '^G0 X' and (not lifted or not exact_stop) then return false;
    end if;
    if line ~ '^G[0-3] X' then has_xy := true; end if;
    for tokens in select regexp_matches(line, '([XYZF])(-?[0-9]+\.[0-9]+)', 'g') loop
      if (tokens[1]='X' and (tokens[2]::numeric < -900 or tokens[2]::numeric > 0))
      or (tokens[1]='Y' and (tokens[2]::numeric < 10 or tokens[2]::numeric > 1310))
      or (tokens[1]='Z' and (tokens[2]::numeric < -50 or tokens[2]::numeric > 100))
      or (tokens[1]='F' and (tokens[2]::numeric <= 0 or tokens[2]::numeric > 30000))
      then return false; end if;
    end loop;
  end loop;
  return has_xy and exact_stop;
end;
$$;
revoke all on function public.rocha_mach3_valid_tap_v2(text) from public, anon, authenticated;

create function public.rocha_mach3_receive_test(device_secret text, requested_job uuid)
returns text language plpgsql stable security definer set search_path=pg_catalog
as $$
declare
  verified text; tap_content text;
  prefix constant text := 'ROCHA-MACH3-PROBE-V1:';
begin
  verified := public.rocha_mach3_probe_test(device_secret);
  if requested_job is null or verified is distinct from prefix||requested_job::text then
    return 'ROCHA-MACH3-RECEIVE-V1:EMPTY';
  end if;
  select t.tap into tap_content
    from public.rocha_mach3_test_device d join public.rocha_cnc_transfer t on t.owner_id=d.owner_id
    where d.secret_hash=sha256(convert_to(device_secret,'UTF8'))
      and d.load_secret_hash=d.secret_hash
      and t.job_id=requested_job;
  if not found then return 'ROCHA-MACH3-RECEIVE-V1:BLOCKED'; end if;
  if not public.rocha_mach3_valid_tap_v2(tap_content) then
    return 'ROCHA-MACH3-RECEIVE-V1:BLOCKED';
  end if;
  return 'ROCHA-MACH3-RECEIVE-V1:' || requested_job::text || ':' || encode(convert_to(tap_content,'UTF8'),'hex');
end;
$$;
revoke all on function public.rocha_mach3_receive_test(text,uuid) from public, anon, authenticated;
grant execute on function public.rocha_mach3_receive_test(text,uuid) to anon, authenticated;
commit;
