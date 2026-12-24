// The picture of the assistant on the home page. In VibeCast: python tools/tiles/tiles.py <this file> <tile folder of this repository>

SCENES.assistant = () => { // A ball of light, with things one may be in the mood for around it.
  const card = (x, y, w, h, turn, fill, inside) => `<g transform="translate(${x} ${y}) rotate(${turn})"><rect x="${-w / 2 - 2}" y="${-h / 2 + 6}" width="${w + 4}" height="${h}" rx="8" fill="#0a0418" opacity=".6" filter="${blur(6)}"/>
    <svg x="${-w / 2}" y="${-h / 2}" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><defs><clipPath id="k${x}"><rect width="${w}" height="${h}" rx="8"/></clipPath></defs><g clip-path="url(#k${x})"><rect width="${w}" height="${h}" fill="${fill}"/>${inside}</g></svg>
    <rect x="${-w / 2 + .6}" y="${-h / 2 + .6}" width="${w - 1.2}" height="${h - 1.2}" rx="7.500" fill="none" stroke="#fff" stroke-opacity=".28" stroke-width="1.200"/></g>`;
  const star = (x, y, s, o) => `<path transform="translate(${x} ${y}) scale(${s})" d="M0 -10L2.400 -2.400 10 0 2.400 2.400 0 10 -2.400 2.400 -10 0 -2.400 -2.400Z" fill="#fff" opacity="${o}"/>`;
  const fire = `<path d="M0 46H84V56H0Z" fill="#2a0d08"/><ellipse cx="42" cy="46" rx="34" ry="20" fill="#ff8a2a" opacity=".35"/><path d="M42 8C46 19 60 24 57 38 55 47 48 49 42 49 35 49 28 46 27 37 26 30 32 28 33 21 37 24 38 26 38 29 41 24 43 17 42 8Z" fill="${lin(["#ffd56b", "#ff7a22", "#e33a18"])}"/><path d="M42 27C45 33 50 36 48 42 46 47 38 47 36 42 35 38 40 35 42 27Z" fill="#fff0b8"/><rect x="22" y="46" width="40" height="5" rx="2.500" fill="#7a3a1c"/>`;
  const snow = `<circle cx="37" cy="24" r="11" fill="#fff3d0"/><path d="M0 84V62L18 44 32 60 42 50 56 64V84Z" fill="#dfeaff"/><path d="M12 72L18 56 24 72ZM36 76L43 58 50 76Z" fill="#1c4a52"/><g fill="#fff"><circle cx="9" cy="14" r="1.500"/><circle cx="20" cy="26" r="1.200"/><circle cx="48" cy="42" r="1.300"/><circle cx="12" cy="38" r="1.100"/><circle cx="50" cy="8" r="1.300"/></g>`;
  const pad = `<path d="M17 19H43C52 19 55 31 55 38 55 45 47 45 43 38L41 35H19L17 38C13 45 5 45 5 38 5 31 8 19 17 19Z" fill="#f4f1ff"/><path d="M18 23V31M14 27H22" stroke="#4a3aa8" stroke-width="3" stroke-linecap="round"/><circle cx="41" cy="24.500" r="2.200" fill="#e84a6a"/><circle cx="45" cy="29" r="2.200" fill="#2aa7c9"/>`;
  return {
    back: all(lin(["#5a49c9", "#2c1c63", "#120a2b"], 1, 0, .1, 1)) + glow(238, 104, 175, "#b06af0", .65) + glow(262, 150, 110, "#ff9a4a", .45)
      + [62, 92, 126, 164].map((r, i) => `<circle cx="238" cy="104" r="${r}" fill="none" stroke="#fff" stroke-width="1.200" opacity="${.24 - i * .05}"/>`).join("") + star(150, 38, .5, .7) + star(306, 88, .45, .7) + star(176, 182, .4, .6) + star(296, 24, .35, .5),
    front: card(290, 48, 56, 84, 9, lin(["#2a4a86", "#8fb4e6"]), snow) + card(184, 52, 60, 56, -10, lin(["#ff8ac0", "#7a4ae0"], 0, 0, 1, 1), pad)
      + `<circle cx="236" cy="108" r="52" fill="#ffb14a" opacity=".5" filter="${blur(14)}"/><defs><clipPath id="ball"><circle cx="236" cy="106" r="40"/></clipPath></defs><g clip-path="url(#ball)"><rect x="190" y="60" width="92" height="92" fill="#3a1a5a"/>
        <circle cx="212" cy="90" r="38" fill="${rad([[0, "#f25c54", 1], [1, "#f25c54", 0]])}"/><circle cx="262" cy="92" r="42" fill="${rad([[0, "#7f6cff", 1], [1, "#7f6cff", 0]])}"/><circle cx="234" cy="136" r="42" fill="${rad([[0, "#ffc23f", 1], [1, "#ffc23f", 0]])}"/><circle cx="244" cy="104" r="24" fill="${rad([[0, "#5fd6f6", 1], [1, "#5fd6f6", 0]])}"/>
        <ellipse cx="224" cy="82" rx="24" ry="15" fill="${rad([[0, "#ffffff", .75], [1, "#ffffff", 0]])}"/></g><circle cx="236" cy="106" r="39.500" fill="none" stroke="#fff" stroke-opacity=".35"/>`
      + card(284, 158, 84, 56, -6, lin(["#4a1a12", "#8d2f16"]), fire) + star(196, 152, .8, .95) + star(212, 168, .4, .8),
  };
};
